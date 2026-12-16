using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.GS.Keeps;

namespace DOL.GS;

/// <summary>Physical, separated siege camps. Failed projections never count as attendance.</summary>
public static class AutonomousRvrRally
{
    public const int ArrivalRadius = 100;
    public const int CampRadius = 9000;
    public const int MinimumKeepDistance = 6500;
    public const int PostVariations = 24;

    /// <summary>Bump whenever AttackerPost or PostVariations changes: saved rally posts from older rules are discarded.</summary>
    public const int PostAlgorithmVersion = 1;

    private static readonly ConcurrentDictionary<(int Keep,eRealm Attacker,eRealm Defender), int> Orientations = new();

    /// <summary>The slots of one block (a post block holds eight, see <see cref="AttackerPost"/>).</summary>
    public const int BlockSize = 8;

    /// <summary>
    /// Siege rework phase 4: a group of up to eight takes the first block no other group uses, so one warband stands together
    /// in one compact block (before, the first free slots were taken one by one and a group could straddle two blocks).
    /// Null when the group is larger than a block or no whole block is free; the caller then takes free slots one by one.
    /// </summary>
    public static int[] BlockAlignedSlots(System.Collections.Generic.ISet<int> used, int count, int capacity)
    {
        if (count < 1 || count > BlockSize) return null;
        for (int start = 0; start + BlockSize <= capacity; start += BlockSize)
        {
            bool free = true;
            for (int slot = start; slot < start + BlockSize && free; slot++)
                free = !used.Contains(slot);
            if (free) return Enumerable.Range(start, count).ToArray();
        }
        return null;
    }

    public static Vector3 AttackerPost(Vector3 center, int keepId, bool primaryAttacker, int slot, int variation = 0)
    {
        double angle = (keepId % 8) * Math.PI / 4 + (primaryAttacker ? 0 : Math.PI);
        Vector3 outward = new((float)Math.Cos(angle), (float)Math.Sin(angle), 0);
        Vector3 sideways = new(-outward.Y, outward.X, 0);
        // Compact eight-person blocks with clear space between warbands.
        int block = slot / 8;
        float across = (block % 4 - 1.5f) * 650 + (slot % 2 - 0.5f) * 100;
        // A cliff can block every point on the same outward ray. Try modest
        // lateral offsets within this army's wing, never the opposing camp.
        across += (variation / 6) switch { 1 => 300, 2 => -300, _ => 0 };
        float depthOffset = variation < 18 ? variation % 6 * 400 : -(variation - 17) * 100;
        float depth = (block / 4 - 1.5f) * 650 + (slot % 8 / 2 - 1.5f) * 100 + depthOffset;
        return center + outward * (CampRadius + depth) + sideways * across;
    }

    public static bool TryPost(GameBot bot, AbstractGameKeep keep, AutonomousRvrEventLayer.RallyOrder order,
        int memberIndex, out Vector3 point)
    {
        int slot = order.Slots[memberIndex];
        point = default;
        var nav = PathfindingProvider.Instance;
        Vector3 center = new(keep.X, keep.Y, keep.Z);
        // Choose a shared pair of separated wings; both armies agree on it.
        int orientation = Orientations.GetOrAdd((keep.KeepID,order.Attacker,order.Defender), _ => ChooseOrientation(keep,order.Attacker));
        bool primary = bot.Realm == order.Attacker;
        // Owner 2026-11-02: an army still at home reaches this keep through the frontier teleporter, so its post
        // has to be proven from that landing pad. The check used to run only when the bot already stood in the
        // keep's region, so a post was validated from a point the bot would never occupy: one on the wrong side
        // of a wall from the landing looked perfect, and the rally starved at the muster instead of marching
        // (eight members assigned to Dun Crimthain, not one present). No teleporter into that region keeps the
        // old acceptance rather than refusing every post.
        var passage = AutonomousFrontierTransport.Destination(bot.Realm, keep.Region);
        Vector3? routeStart = RouteOriginFor(bot.CurrentRegionID, new(bot.X, bot.Y, bot.Z), keep.Region,
            passage == null ? null : new Vector3(passage.Location.X, passage.Location.Y, passage.Location.Z),
            (ushort)(passage?.Region ?? 0));
        bool shared = CanSharePost(bot.CurrentRegionID, keep.Region, passage != null && passage.Region == keep.Region);
        var key = new AutonomousRvrRallyPostStore.Key(keep.KeepID, order.Attacker, order.Defender, bot.Realm, slot, orientation);
        if (shared && AutonomousRvrRallyPostStore.TryGet(key, out Vector3 saved))
        {
            point = saved;
            return true;
        }
        for (int variation = 0; variation < PostVariations; variation++)
        {
            Vector3 raw = AttackerPost(center, OrientationFor(orientation, primary), primary, slot, variation);
            Zone zone = WorldMgr.GetRegion(keep.Region)?.GetZone((int)raw.X, (int)raw.Y);
            if (zone == null || !AutonomousRealmBoundary.Allows(bot.Realm, keep.Region, zone.ID) ||
                !nav.IsAvailable || !nav.HasNavmesh(zone)) continue;
            Vector3? floor = nav.GetClosestPoint(zone, raw, 72, 72, 4096, nav.DefaultFilters);
            if (!floor.HasValue || Vector2.Distance(new(floor.Value.X, floor.Value.Y), new(center.X, center.Y)) < MinimumKeepDistance)
                continue;
            if (!AutonomousRendezvousNavigation.HasLocalExit(nav, zone, floor.Value)) continue;
            HashSet<ushort> visitedZones = shared ? new HashSet<ushort>() : null;
            if (routeStart.HasValue && !HasRoute(WorldMgr.GetRegion(keep.Region), nav, bot.Realm,
                    routeStart.Value, floor.Value, visitedZones)) continue;
            point = floor.Value;
            if (shared)
            {
                var zoneIds = new HashSet<ushort> { zone.ID };
                if (visitedZones != null) zoneIds.UnionWith(visitedZones);
                var prints = new List<AutonomousRvrRallyPostStore.ZonePrint>(zoneIds.Count);
                bool complete = true;
                foreach (ushort zoneId in zoneIds.OrderBy(id => id))
                {
                    if (!WorldMgr.Zones.TryGetValue(zoneId, out Zone printedZone))
                    {
                        complete = false;
                        break;
                    }
                    string fingerprint = NavigationDoorFingerprint.ForZone(printedZone);
                    if (string.IsNullOrEmpty(fingerprint))
                    {
                        complete = false;
                        break;
                    }
                    prints.Add(new AutonomousRvrRallyPostStore.ZonePrint(zoneId, fingerprint));
                }
                if (complete)
                    AutonomousRvrRallyPostStore.Remember(key, floor.Value, prints);
            }
            return true;
        }
        return false;
    }

    /// <summary>
    /// Owner 2026-12-16: a post is shared when its route origin is fixed: the frontier teleporter's landing pad in the
    /// keep's region (for every bot, also one already in that region), or no teleporter at all for a bot outside it.
    /// A bot reaches TryPost almost only after the teleporter has taken it into the keep's region, so tying the share
    /// to the bot's region left the memory empty.
    /// </summary>
    public static bool CanSharePost(ushort botRegionId, ushort keepRegionId, bool landingInKeepRegion) =>
        landingInKeepRegion || botRegionId != keepRegionId;

    /// <summary>
    /// Where the route to a rally post is proven from: the frontier teleporter's landing pad in the keep's region - the
    /// point an arriving army really occupies - for every bot (owner 2026-12-16: also one already in the region, so the
    /// proven post can be shared and saved); without a landing there, the bot itself when it stands in the keep's
    /// region. Null means no teleporter joins the two regions, so there is nothing to prove and the post is accepted
    /// as before.
    /// </summary>
    public static Vector3? RouteOriginFor(ushort botRegionId, Vector3 botPosition, ushort keepRegionId,
        Vector3? landing, ushort landingRegionId) =>
        landing.HasValue && landingRegionId == keepRegionId ? landing
        : botRegionId == keepRegionId ? botPosition
        : null;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> RouteScopes = new();

    // Diagnostics only (2026-11-09): the slow turns said "HasRoute" without saying who asked; they now carry the caller's name
    // (corridorBy=HasRoute<-Caller).
    public static bool HasRoute(Region region, IPathfindingMgr nav, eRealm realm, Vector3 start, Vector3 goal,
        [System.Runtime.CompilerServices.CallerMemberName] string caller = "") =>
        HasRoute(region, nav, realm, start, goal, null, caller);

    public static bool HasRoute(Region region, IPathfindingMgr nav, eRealm realm, Vector3 start, Vector3 goal,
        ICollection<ushort> visitedZones, [System.Runtime.CompilerServices.CallerMemberName] string caller = "")
    {
        string previousScope = NavQueryProfile.Enter(RouteScopes.GetOrAdd(caller, name => "HasRoute<-" + name));
        try { return HasRouteCore(region, nav, realm, start, goal, visitedZones); }
        finally { NavQueryProfile.Leave(previousScope); }
    }

    private static bool HasRouteCore(Region region, IPathfindingMgr nav, eRealm realm, Vector3 start, Vector3 goal,
        ICollection<ushort> visitedZones = null)
    {
        Zone from = region?.GetZone((int)start.X, (int)start.Y);
        Zone to = region?.GetZone((int)goal.X, (int)goal.Y);
        if (from == null || to == null || !AutonomousRealmBoundary.Allows(realm, region.ID, to.ID)) return false;
        visitedZones?.Add(from.ID);
        visitedZones?.Add(to.ID);
        for (int leg = 0; leg < 10; leg++)
        {
            if (from == to) return AutonomousZoneItinerary.HasCompleteCorridor(nav, from, start, goal);
            if (!AutonomousZoneItinerary.TryNextStep(region, from, to, start, goal, nav, out var next,
                    zone => AutonomousRealmBoundary.Allows(realm, region.ID, zone.ID))) return false;
            start = next.Outside;
            from = region.GetZone((int)start.X, (int)start.Y);
            if (from == null) return false;
            visitedZones?.Add(from.ID);
        }
        return false;
    }

    private static int ChooseOrientation(AbstractGameKeep keep,eRealm attacker)
    {
        return ChooseOrientation(keep.KeepID, keep.Region, keep.Realm, keep.IsRelic,
            new(keep.X, keep.Y, keep.Z), WorldMgr.GetRegion(keep.Region), PathfindingProvider.Instance, attacker);
    }

    public static int ChooseOrientation(int keepId, ushort regionId, eRealm defender, bool relic,
        Vector3 center, Region region, IPathfindingMgr nav, eRealm attacker)
    {
        // These two classic keeps sit against constrained map terrain. A
        // diametrically opposed camp puts one army on an isolated hill or
        // beyond the usable frontier. Installed-mesh validation covers every
        // slot on these perpendicular, still widely separated wings.
        if (regionId == 1 && keepId == 50) return 4 | (2 << 3); // west / south
        if (regionId == 1 && keepId == 58) return 0 | (6 << 3); // east / north
        int cap = relic ? 192 : 128;
        eRealm other=(eRealm)(6-(int)attacker-(int)defender);
        var a=AutonomousFrontierTransport.Destination(attacker,regionId)?.Location;
        var b=AutonomousFrontierTransport.Destination(other,regionId)?.Location;
        int preferred=a==null || b==null ? keepId%8 :
            ((int)Math.Round(Math.Atan2(a.Y-b.Y,a.X-b.X)/(Math.PI/4))+8)%8;
        int best = preferred, bestScore = -1;
        for (int offset = 0; offset < 8; offset++)
        {
            int orientation = (preferred + (offset%2==0 ? offset/2 : -(offset+1)/2)+8) % 8;
            int[] scores = new int[2];
            for (int side = 0; side < 2; side++)
            for (int slot = 0; slot < cap; slot += 8)
            {
                Vector3 raw = AttackerPost(center, orientation, side == 0, slot);
                Zone zone = region?.GetZone((int)raw.X, (int)raw.Y);
                if (zone != null && AutonomousRealmBoundary.Allows(side == 0 ? attacker : other, regionId, zone.ID) &&
                    nav.IsAvailable && nav.HasNavmesh(zone) &&
                    nav.GetClosestPoint(zone, raw, 72, 72, 4096, nav.DefaultFilters).HasValue) scores[side]++;
            }
            int score = Math.Min(scores[0], scores[1]);
            if (score > bestScore) { bestScore = score; best = orientation; }
            if (score == cap / 8) break;
        }
        return best | (best << 3);
    }

    public static int OrientationFor(int pair, bool primary) => primary ? pair & 7 : (pair >> 3) & 7;

}
