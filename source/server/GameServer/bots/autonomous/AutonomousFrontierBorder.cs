using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text.Json;

namespace DOL.GS;

/// <summary>
/// Owner 2026-11-21: the route of an RvR party in a frontier zone stays at least <see cref="Margin"/> units from the big borders of the
/// walkable ground (the outer sides of the zone and the long contours inside it: ridges, cliff lines) wherever the ground allows it.
/// The first version moved every waypoint of the Detour path by itself and made the party zigzag (346 turns of more than 100 degrees in 40
/// test routes, 24% longer); this one moves nothing: the polygons within the margin carry a flag (<see cref="EDtPolyFlags.NearBorder"/>,
/// set once per zone at load, as the door flags are) and the route is asked of Detour again with that flag left out.
/// The borders come from navmesh/border-field.json, made from the meshes by tools/navmesh_splice/borderfield.py (regenerate it after
/// rebuilding meshes): for each frontier zone a grid of 256 x 256 cells with the distance to the nearest big border (the small holes, the
/// keeps and the stretches where the zone joins another one are not borders), and the ellipses of the walls that are left alone (a wall
/// with a forced passage in the middle, which the bots already handle; inside them there is no margin). Without the file, or in a zone it
/// does not list, nothing changes.
/// The route: the ordinary Detour path is the guide. Its first and last nodes that lie on allowed ground (the margin kept, or inside an
/// ellipse) are where the route enters and leaves the margin ground; between them Detour is asked for the path with the flagged polygons
/// left out; the start and the goal join it with ordinary paths. When there is no such path (the guide has fewer than two allowed nodes,
/// the allowed ground is cut in two, the way is much longer), the ordinary path stays.
/// </summary>
public static class AutonomousFrontierBorder
{
    /// <summary>Owner 2026-11-21: the distance from a big border (from the band of ground within 300 units of it) a party route keeps.</summary>
    public const float Margin = 1000f;

    /// <summary>A route of the margin is used only when it is no longer than this many times the ordinary one.</summary>
    public const float LongestDetour = 1.6f;

    /// <summary>How far from a guide node the allowed ground is looked for.</summary>
    private const float SnapRange = 128f;
    private const float SnapHeight = 512f;

    private const int OffMesh = 255;

    /// <summary>One zone's grid, as the file holds it.</summary>
    public sealed class ZoneField
    {
        public ushort Region { get; init; }
        public int X { get; init; }
        public int Y { get; init; }
        public int Cell { get; init; }
        public int Grid { get; init; }
        public int Unit { get; init; }
        public byte[] Data { get; init; } = [];
        public (int X, int Y, int HalfWidth, int HalfHeight)[] Exempt { get; init; } = [];
    }

    private static readonly Lazy<Dictionary<ushort, ZoneField>> Fields = new(Load);

    // The server's folder; tools running elsewhere use the current directory.
    public static string FilePath => File.Exists(Path.Combine(AppContext.BaseDirectory, "navmesh", "border-field.json"))
        ? Path.Combine(AppContext.BaseDirectory, "navmesh", "border-field.json")
        : Path.Combine(Environment.CurrentDirectory, "navmesh", "border-field.json");

    /// <summary>True when the file lists this zone (its party routes then keep the margin from the big borders).</summary>
    public static bool Covers(Zone zone) => FieldOf(zone) != null;

    public static ZoneField FieldOf(Zone zone) =>
        zone != null && Fields.Value.TryGetValue(zone.ID, out ZoneField field) && (zone.ZoneRegion == null || field.Region == zone.ZoneRegion.ID)
            ? field : null;

    /// <summary>
    /// The distance from the point to the nearest big border, in units, or null when the point is off the mesh (or off the grid). The
    /// cell the point falls in; the file keeps one byte per cell (units / 8, 255 = off the mesh). Pure.
    /// </summary>
    public static float? DistanceAt(ZoneField field, float x, float y)
    {
        int column = (int)MathF.Floor((x - field.X) / field.Cell);
        int row = (int)MathF.Floor((y - field.Y) / field.Cell);
        if (column < 0 || row < 0 || column >= field.Grid || row >= field.Grid) return null;
        int value = field.Data[row * field.Grid + column];
        return value == OffMesh ? null : value * field.Unit;
    }

    /// <summary>Whether the point is inside one of the zone's exempt ellipses (a wall with a forced passage). Pure.</summary>
    public static bool IsExempt(ZoneField field, float x, float y)
    {
        foreach ((int cx, int cy, int halfWidth, int halfHeight) in field.Exempt)
        {
            if (halfWidth <= 0 || halfHeight <= 0) continue;
            double dx = (x - cx) / halfWidth, dy = (y - cy) / halfHeight;
            if (dx * dx + dy * dy <= 1) return true;
        }

        return false;
    }

    /// <summary>
    /// Whether a route may use the ground at this point: the margin from the big borders is kept, or the point is inside an exempt ellipse.
    /// A point off the grid or off the mesh is not judged (true). Pure.
    /// </summary>
    public static bool IsAllowed(ZoneField field, float x, float y) =>
        DistanceAt(field, x, y) is not { } distance || distance >= Margin || IsExempt(field, x, y);

    /// <summary>
    /// The centres of the grid cells whose ground the party routes leave out: on the mesh, nearer to a big border than the margin, and not
    /// inside an exempt ellipse. Pure.
    /// </summary>
    public static List<(float X, float Y)> MarginCells(ZoneField field)
    {
        var cells = new List<(float, float)>();
        for (int row = 0; row < field.Grid; row++)
            for (int column = 0; column < field.Grid; column++)
            {
                int value = field.Data[row * field.Grid + column];
                if (value == OffMesh || value * field.Unit >= Margin) continue;
                float x = field.X + column * field.Cell + field.Cell / 2f, y = field.Y + row * field.Cell + field.Cell / 2f;
                if (!IsExempt(field, x, y)) cells.Add((x, y));
            }

        return cells;
    }

    /// <summary>Flags the polygons within the margin of the zone's big borders when its mesh is loaded.</summary>
    public static void MarkMargin(Zone zone)
    {
        ZoneField field = FieldOf(zone);
        if (field == null) return;
        try
        {
            List<(float X, float Y)> cells = MarginCells(field);
            int flagged = LocalPathfindingMgr.FlagPolysInCells(zone, cells, field.Cell / 2f, EDtPolyFlags.NearBorder);
            Say($"FRONTIER_BORDER_MARKED zone={zone.ID} cells={cells.Count} polygons={flagged}", null);
        }
        catch (Exception exception)
        {
            Say($"The margin of zone {zone.ID} could not be marked", exception);
        }
    }

    /// <summary>Added to the score of a zone crossing that is not on allowed ground on both sides, so that one that is comes first.</summary>
    public const float OffMarginSeamPenalty = 1e11f;

    /// <summary>
    /// Whether the zone's route ground allows this point: the margin from the big borders kept, or inside an exempt ellipse. A zone the
    /// file does not list allows everything.
    /// </summary>
    public static bool IsAllowedAt(Zone zone, float x, float y) => FieldOf(zone) is not { } field || IsAllowed(field, x, y);

    /// <summary>
    /// Owner 2026-11-21: the planner of the zone crossings prefers a crossing whose two sides are on allowed ground (the "green" ground at
    /// least 1,000 units from the big borders) to one at a corner of the zone, next to an outer side; the first of the listed crossings of
    /// Breifine and Emain Macha, 96 units from Emain's west side on a ledge 8,140 high, sent two bots back and forth. Pure.
    /// </summary>
    public static float SeamPenaltyFor(bool insideAllowed, bool outsideAllowed) => insideAllowed && outsideAllowed ? 0f : OffMarginSeamPenalty;

    /// <summary>The penalty of a crossing from one zone to the next (see <see cref="SeamPenaltyFor"/>).</summary>
    public static float SeamPenalty(Zone from, Vector3 inside, Zone to, Vector3 outside) =>
        SeamPenaltyFor(IsAllowedAt(from, inside.X, inside.Y), IsAllowedAt(to, outside.X, outside.Y));

    /// <summary>The filters of the ordinary path with the margin ground left out.</summary>
    public static EDtPolyFlags[] MarginFilters(EDtPolyFlags[] filters) => [filters[0], filters[1] | EDtPolyFlags.NearBorder];

    /// <summary>
    /// The indexes of the first and the last guide node on allowed ground, or false when there are fewer than two of them. Pure.
    /// </summary>
    public static bool TryEnds(Func<int, bool> allowed, int count, out int first, out int last)
    {
        first = last = -1;
        for (int i = 0; i < count; i++)
        {
            if (!allowed(i)) continue;
            if (first < 0) first = i;
            last = i;
        }

        return first >= 0 && last > first;
    }

    /// <summary>The length of the polyline of the first <paramref name="count"/> nodes.</summary>
    public static float Length(ReadOnlySpan<WrappedPathfindingNode> nodes, int count)
    {
        float length = 0;
        for (int i = 1; i < count; i++)
            length += Vector3.Distance(nodes[i - 1].Position, nodes[i].Position);
        return length;
    }

    /// <summary>
    /// Replaces the ordinary route held in <paramref name="nodes"/> (the first <paramref name="count"/> nodes, the guide) by the one that
    /// leaves the margin ground out, when there is one; <paramref name="routed"/> is its node count. False, with the nodes untouched, when
    /// the zone is not listed, the guide has fewer than two nodes on allowed ground, Detour finds no complete path of the margin or of the
    /// legs, the nodes do not fit, or the route is more than <see cref="LongestDetour"/> times as long as the guide.
    /// </summary>
    public static bool TryRoute(IPathfindingMgr nav, Zone zone, Vector3 start, Vector3 target, EDtPolyFlags[] filters,
        WrappedPathfindingNode[] nodes, int count, out int routed)
    {
        routed = count;
        ZoneField field = FieldOf(zone);
        if (field == null || nav == null || count < 3 || !TryEnds(i => IsAllowed(field, nodes[i].Position.X, nodes[i].Position.Y), count,
                out int first, out int last))
            return false;

        EDtPolyFlags[] marginFilters = MarginFilters(filters);
        Vector3? enter = nav.GetClosestPoint(zone, nodes[first].Position, SnapRange, SnapRange, SnapHeight, marginFilters);
        Vector3? leave = nav.GetClosestPoint(zone, nodes[last].Position, SnapRange, SnapRange, SnapHeight, marginFilters);
        if (enter is not { } from || leave is not { } to)
            return false;

        int capacity = nodes.Length;
        WrappedPathfindingNode[] middle = ArrayPool<WrappedPathfindingNode>.Shared.Rent(capacity);
        WrappedPathfindingNode[] before = ArrayPool<WrappedPathfindingNode>.Shared.Rent(capacity);
        WrappedPathfindingNode[] after = ArrayPool<WrappedPathfindingNode>.Shared.Rent(capacity);
        WrappedPathfindingNode[] joined = ArrayPool<WrappedPathfindingNode>.Shared.Rent(capacity);
        try
        {
            PathfindingResult inside = nav.GetPathStraight(zone, from, to, marginFilters, middle);
            if (inside.Status != PathfindingStatus.PathFound || inside.NodeCount < 2)
                return false;
            PathfindingResult head = nav.GetPathStraight(zone, start, from, filters, before);
            PathfindingResult tail = nav.GetPathStraight(zone, to, target, filters, after);
            if (head.Status != PathfindingStatus.PathFound || tail.Status != PathfindingStatus.PathFound || head.NodeCount < 1 || tail.NodeCount < 1)
                return false;

            // The start node of the guide, then the way to the margin ground, the path inside it and the way out of it.
            int total = 0;
            joined[total++] = nodes[0];
            for (int i = 1; i < head.NodeCount && total < capacity; i++) joined[total++] = before[i];
            for (int i = 0; i < inside.NodeCount && total < capacity; i++) joined[total++] = middle[i];
            for (int i = 1; i < tail.NodeCount && total < capacity; i++) joined[total++] = after[i];
            if (total >= capacity)
                return false;
            total = LocalPathfindingMgr.MergeCoincidentNodes(joined.AsSpan(0, total), total);

            if (Length(joined, total) > LongestDetour * Math.Max(1f, Length(nodes, count)))
                return false;

            Array.Copy(joined, nodes, total);
            routed = total;
            return true;
        }
        finally
        {
            ArrayPool<WrappedPathfindingNode>.Shared.Return(middle);
            ArrayPool<WrappedPathfindingNode>.Shared.Return(before);
            ArrayPool<WrappedPathfindingNode>.Shared.Return(after);
            ArrayPool<WrappedPathfindingNode>.Shared.Return(joined);
        }
    }

    /// <summary>Reads the file's text (the server's loader and the tests): zone id to its field.</summary>
    public static Dictionary<ushort, ZoneField> Parse(string json)
    {
        var result = new Dictionary<ushort, ZoneField>();
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        int grid = root.GetProperty("grid").GetInt32();
        int unit = root.GetProperty("unit").GetInt32();
        foreach (JsonProperty zone in root.GetProperty("zones").EnumerateObject())
        {
            JsonElement value = zone.Value;
            byte[] data = Convert.FromBase64String(value.GetProperty("data").GetString() ?? string.Empty);
            if (data.Length != grid * grid) continue;
            var exempt = new List<(int, int, int, int)>();
            foreach (JsonElement ellipse in value.GetProperty("exempt").EnumerateArray())
                exempt.Add((ellipse[0].GetInt32(), ellipse[1].GetInt32(), ellipse[2].GetInt32(), ellipse[3].GetInt32()));
            result[ushort.Parse(zone.Name)] = new ZoneField
            {
                Region = value.GetProperty("region").GetUInt16(),
                X = value.GetProperty("x").GetInt32(),
                Y = value.GetProperty("y").GetInt32(),
                Cell = value.GetProperty("cell").GetInt32(),
                Grid = grid,
                Unit = unit,
                Data = data,
                Exempt = exempt.ToArray(),
            };
        }

        return result;
    }

    private static Dictionary<ushort, ZoneField> Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new Dictionary<ushort, ZoneField>();
            Dictionary<ushort, ZoneField> fields = Parse(File.ReadAllText(FilePath));
            Say($"FRONTIER_BORDER_LOADED zones={fields.Count} margin={Margin}", null);
            return fields;
        }
        catch (Exception exception)
        {
            Say("navmesh/border-field.json could not be read; the frontier routes keep no margin from the borders", exception);
            return new Dictionary<ushort, ZoneField>();
        }
    }

    // The log needs the server's logger; a tool or a test that loads the meshes without it must still work.
    private static void Say(string message, Exception exception)
    {
        try
        {
            var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousFrontierBorder));
            if (exception == null) log.Info(message);
            else log.Warn(message, exception);
        }
        catch (Exception)
        {
        }
    }
}
