using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace DOL.GS;

/// <summary>
/// Owner 2026-11-25: the patrol zone of a stealth class on its own (the ambusher, <see cref="AutonomousRvrFormation.IsAmbusher"/>) is not a
/// frontier zone but one of six rectangles, one for each wall that closes the entry area of a portal keep in Emain Macha, Odin's Gate and
/// Hadrian's Wall (positions in docs/FRONTIER-GATES.md). A rectangle is as long as its wall and reaches <see cref="HalfDepth"/> units to
/// each side of it, so the wall cuts it in two halves: the enemy entry area on one side, the open frontier on the other. Each ambusher is
/// given one rectangle, among the six (for the moment the four that are not in its own realm's frontier, <see cref="ExcludeOwnFrontier"/>),
/// the one that holds the fewest ambushers of its realm, and patrols random walkable points in it.
/// </summary>
public static class AutonomousRvrAmbushAreas
{
    /// <summary>How far a rectangle reaches to each side of its wall (owner 2026-11-25: 4,000).</summary>
    public const float HalfDepth = 4_000f;

    /// <summary>How far the next patrol point of a rectangle is, at least, from the last one (the zones' 10,000 is longer than the rectangle).</summary>
    public const double MinimumPointSpacing = 2_500;

    /// <summary>
    /// Owner 2026-11-26: the ambusher must get this close to a rectangle point before it counts as reached and qualifies for the pause.
    /// The controller uses the same radius for its arrival check; other patrol types keep their own radii.
    /// </summary>
    public const int ArrivalRadius = 300;

    /// <summary>Owner 2026-11-26: after reaching a rectangle point in stealth, the solo ambusher waits this long before the next point.</summary>
    public const long PatrolPauseMilliseconds = 45_000;

    /// <summary>
    /// Owner 2026-11-26: a solo ambusher pauses at a reached rectangle point only while it is stealthed and not fighting. Pure.
    /// </summary>
    public static bool PausesAtPoint(bool ambushPoint, bool solo, bool stealthed, bool atPoint, bool inFight) =>
        ambushPoint && solo && stealthed && atPoint && !inFight;

    /// <summary>The id of every patrol point of a rectangle starts with this, followed by the rectangle's index and the point's.</summary>
    public const string PointIdPrefix = "rvr-ambush-";

    // The patrol points of a rectangle are kept beside the zones' (AutonomousRvrPatrolPoints) under a zone number of their own.
    private const ushort PointsZoneBase = 9_000;

    /// <summary>True for the synthetic zone number that holds one rectangle's patrol points.</summary>
    public static bool IsAmbushPointsZone(ushort zone) => zone >= PointsZoneBase;

    // A safety net only, as for the patrol zones: an entry nobody has asked for in four hours belongs to a bot that is gone.
    private const long AssignmentMemoryMilliseconds = 4 * 60 * 60_000;

    /// <summary>
    /// Owner 2026-11-25, "per il momento": a bot is not given the rectangles in its own realm's frontier (Albion not Hadrian's Wall, Midgard
    /// not Odin's Gate, Hibernia not Emain Macha), only the four in the other two. Set to false to give a bot any of the six.
    /// </summary>
    public const bool ExcludeOwnFrontier = true;

    /// <summary>
    /// One rectangle. <paramref name="Gate"/> is the middle of the wall's gate, <paramref name="AxisDegrees"/> the direction of the wall in
    /// the map's X,Y plane, <paramref name="OutwardSign"/> which way along the wall's normal leads away from the entry area (to the open
    /// frontier), <paramref name="WallLength"/> the length of the wall, which is the length of the rectangle.
    /// </summary>
    public sealed record Area(int Index, string Name, ushort Region, ushort Zone, Vector3 Gate, int AxisDegrees, int OutwardSign, float WallLength)
    {
        /// <summary>The zone number under which the rectangle's patrol points are stored.</summary>
        public ushort PointsZone => (ushort)(PointsZoneBase + Index);

        /// <summary>Unit vector along the wall.</summary>
        public Vector2 Along => new(MathF.Cos(AxisDegrees * MathF.PI / 180f), MathF.Sin(AxisDegrees * MathF.PI / 180f));

        /// <summary>Unit vector across the wall, pointing from the entry area to the open frontier.</summary>
        public Vector2 Outward
        {
            get
            {
                Vector2 along = Along;
                return new(-along.Y * OutwardSign, along.X * OutwardSign);
            }
        }

        public float HalfLength => WallLength / 2f;

        /// <summary>A point of the map from its position along the wall and across it (positive across = the frontier side), from the gate.</summary>
        public Vector2 World(float along, float across) => new Vector2(Gate.X, Gate.Y) + Along * along + Outward * across;

        /// <summary>The position of a map point along the wall and across it, from the gate.</summary>
        public (float Along, float Across) Local(float x, float y)
        {
            Vector2 offset = new(x - Gate.X, y - Gate.Y);
            return (Vector2.Dot(offset, Along), Vector2.Dot(offset, Outward));
        }

        public bool Contains(float x, float y)
        {
            (float along, float across) = Local(x, y);
            return MathF.Abs(along) <= HalfLength && MathF.Abs(across) <= HalfDepth;
        }

        /// <summary>The four corners, in order round the rectangle.</summary>
        public Vector2[] Corners() =>
            [World(-HalfLength, -HalfDepth), World(HalfLength, -HalfDepth), World(HalfLength, HalfDepth), World(-HalfLength, HalfDepth)];
    }

    /// <summary>
    /// The six rectangles, one per wall (docs/FRONTIER-GATES.md): the gate centre, the direction of the wall and its length come from the
    /// navmesh and the Door table; the outward sign points away from the portal keep.
    /// </summary>
    public static readonly Area[] All =
    [
        new(0, "Emain Macha, Midgard entry", 200, 214, new(448810, 298626, 4256), 90, 1, 5395),
        new(1, "Emain Macha, Albion entry", 200, 214, new(448817, 340604, 3456), 90, 1, 5424),
        new(2, "Odin's Gate, Hibernia entry", 100, 115, new(623459, 584608, 5464), 110, -1, 5433),
        new(3, "Odin's Gate, Albion entry", 100, 115, new(622052, 626564, 5027), 89, -1, 5442),
        new(4, "Hadrian's Wall, Hibernia entry", 1, 15, new(610032, 319468, 3872), 0, 1, 5046),
        new(5, "Hadrian's Wall, Midgard entry", 1, 15, new(652209, 320672, 4312), 25, 1, 5508),
    ];

    /// <summary>The rectangle that holds this point, or null.</summary>
    public static Area At(ushort region, float x, float y) =>
        All.FirstOrDefault(area => area.Region == region && area.Contains(x, y));

    /// <summary>True when the point is inside any of the six rectangles.</summary>
    public static bool IsInside(ushort region, float x, float y) => At(region, x, y) != null;

    /// <summary>
    /// The database id of a bot from the force id the controller gives a bot with no group, <c>rvr-&lt;database id&gt;</c>. The objective ids
    /// (<c>rvr-keep-</c>, <c>rvr-roam-</c> and the like) are not force ids, and a group's id starts with its realm: they give false.
    /// </summary>
    public static bool TryGetSoloBotId(string forceId, out long botId)
    {
        botId = 0;
        return forceId != null && forceId.Length > 4 && forceId.StartsWith("rvr-", StringComparison.Ordinal) && char.IsDigit(forceId[4]) &&
               long.TryParse(forceId.AsSpan(4), out botId);
    }

    /// <summary>True for the id of a patrol point of a rectangle.</summary>
    public static bool IsAmbushPoint(string objectiveId) =>
        objectiveId != null && objectiveId.StartsWith(PointIdPrefix, StringComparison.Ordinal);

    /// <summary>
    /// How near the wall a candidate patrol point may be: the wall is about 300 units thick and its gatehouse and towers reach about 400
    /// to each side, so a point closer than this would stand in the wall's own footprint, where the mesh has only the walkway.
    /// </summary>
    public const float WallClearance = 500f;

    /// <summary>
    /// Candidate patrol points: <paramref name="along"/> columns along the wall and <paramref name="acrossPerSide"/> rows on each side of
    /// it, the middle of each cell, the rows between <see cref="WallClearance"/> and <see cref="HalfDepth"/> from the wall. Each comes
    /// with the side of the wall it is on (<c>FrontierSide</c> true on the open-frontier side). Pure.
    /// </summary>
    public static IEnumerable<(Vector2 Point, bool FrontierSide)> GridPoints(Area area, int along, int acrossPerSide)
    {
        float rowHeight = (HalfDepth - WallClearance) / acrossPerSide;
        for (int i = 0; i < along; i++)
            for (int side = -1; side <= 1; side += 2)
                for (int k = 0; k < acrossPerSide; k++)
                {
                    float u = -area.HalfLength + (i + 0.5f) * 2f * area.HalfLength / along;
                    float v = side * (WallClearance + (k + 0.5f) * rowHeight);
                    yield return (area.World(u, v), side > 0);
                }
    }

    private sealed record Assignment(eRealm Realm, int Area, long SeenTick);
    private static readonly object Sync = new();
    private static readonly Dictionary<long, Assignment> Assigned = new();

    /// <summary>
    /// The rectangles a bot of this realm may be given: all six, or (<see cref="ExcludeOwnFrontier"/>) the four that are not in the region of
    /// its own realm's frontier (<see cref="RealmRaidNeutralEvents.HomeRegion"/>: Albion 1, Midgard 100, Hibernia 200).
    /// </summary>
    public static IEnumerable<Area> AllowedFor(eRealm realm) =>
        All.Where(area => !(ExcludeOwnFrontier && area.Region == RealmRaidNeutralEvents.HomeRegion(realm)));

    /// <summary>
    /// The rectangle of a bot on its own: the one it already has, or, for a new one, the rectangle, among those <see cref="AllowedFor"/> its
    /// realm, that holds the fewest bots of the bot's realm (a tie is drawn at random). Bots of other realms do not count, and there is no
    /// limit per rectangle.
    /// </summary>
    public static Area AssignFor(long botId, eRealm realm, long nowTick, Random random = null)
    {
        int[] counts;
        int chosen;
        lock (Sync)
        {
            foreach (var old in Assigned.Where(entry => nowTick - entry.Value.SeenTick > AssignmentMemoryMilliseconds).ToArray())
                Assigned.Remove(old.Key);
            if (Assigned.TryGetValue(botId, out Assignment known))
            {
                Assigned[botId] = known with { SeenTick = nowTick };
                return All[known.Area];
            }
            counts = new int[All.Length];
            foreach (Assignment assignment in Assigned.Values.Where(assignment => assignment.Realm == realm))
                counts[assignment.Area]++;
            int[] allowed = [.. AllowedFor(realm).Select(area => area.Index)];
            int fewest = allowed.Min(index => counts[index]);
            int[] least = [.. allowed.Where(index => counts[index] == fewest)];
            chosen = least[(random ?? Random.Shared).Next(least.Length)];
            Assigned[botId] = new Assignment(realm, chosen, nowTick);
        }
        // One line per new assignment (a bot on its own is not worth a line in the patrol-point log): who, where, and what each
        // rectangle held of its realm before.
        try
        {
            var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrAmbushAreas));
            if (log.IsInfoEnabled)
                log.Info($"RVR_AMBUSH_ASSIGNED bot={botId} realm={realm} area=\"{All[chosen].Name}\" index={chosen} heldBefore={string.Join(",", counts)}");
        }
        catch { }
        return All[chosen];
    }

    /// <summary>The bot has a group (or another task) and is no longer an ambusher: its place in a rectangle is free.</summary>
    public static void Release(long botId)
    {
        lock (Sync)
            Assigned.Remove(botId);
    }
}
