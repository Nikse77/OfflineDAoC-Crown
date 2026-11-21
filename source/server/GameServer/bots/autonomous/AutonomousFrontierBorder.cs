using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text.Json;
using System.Threading;

namespace DOL.GS;

/// <summary>
/// Owner 2026-11-21: the route of an RvR party in a frontier zone keeps at least <see cref="Margin"/> units from the big borders of the
/// walkable ground: the outer sides of the zone and the long contours inside it (ridges, cliff lines). It replaces the map-edge margin of
/// 600 units (2026-11-02), which only knew the sides of a zone rectangle and applied to every zone.
/// The borders come from navmesh/border-field.json, made from the meshes by tools/navmesh_splice/borderfield.py (regenerate it after
/// rebuilding meshes): for each frontier zone a grid of 256 x 256 cells with the distance to the nearest big border (the small holes, the
/// keeps and the stretches where the zone joins another one are not borders), and the ellipses of the walls that are left alone (a wall with
/// a forced passage in the middle, which the bots already handle). Without the file, or in a zone it does not list, nothing changes.
/// A waypoint nearer than the margin is moved to the nearest point that keeps it, put back on the mesh, and only kept there when the
/// ground is clear to the waypoint before it and to the one after it; otherwise it stays where Detour put it (a bottleneck, a corner).
/// </summary>
public static class AutonomousFrontierBorder
{
    /// <summary>Owner 2026-11-21: the distance from a big border a party route is kept at.</summary>
    public const float Margin = 1000f;

    /// <summary>The farthest a waypoint is moved to reach the margin.</summary>
    public const float MaxMove = 1500f;

    /// <summary>How far the mesh may put the moved point from where it was sent.</summary>
    private const float ReprojectTolerance = 128f;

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
    private static long _tried;
    private static long _moved;

    // The server's folder; tools running elsewhere use the current directory.
    public static string FilePath => File.Exists(Path.Combine(AppContext.BaseDirectory, "navmesh", "border-field.json"))
        ? Path.Combine(AppContext.BaseDirectory, "navmesh", "border-field.json")
        : Path.Combine(Environment.CurrentDirectory, "navmesh", "border-field.json");

    /// <summary>True when the file lists this zone (its routes then keep the margin from the big borders).</summary>
    public static bool Covers(ushort region, ushort zone) =>
        Fields.Value.TryGetValue(zone, out ZoneField field) && field.Region == region;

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
    /// The nearest point to (x, y), within <see cref="MaxMove"/>, that is at least <see cref="Margin"/> from the big borders: the rings
    /// of 128 units outward, 16 directions each, the first point that keeps the margin. False when there is none. Pure.
    /// </summary>
    public static bool TryChoose(Func<float, float, float?> distanceAt, float x, float y, out float chosenX, out float chosenY)
    {
        for (float radius = 128; radius <= MaxMove; radius += 128)
        {
            float best = float.MaxValue;
            chosenX = chosenY = 0;
            bool found = false;
            for (int step = 0; step < 16; step++)
            {
                double angle = step * Math.PI / 8;
                float px = x + radius * (float)Math.Cos(angle), py = y + radius * (float)Math.Sin(angle);
                if (distanceAt(px, py) is not { } distance || distance < Margin) continue;
                // The farthest from the border among the points of the ring (a point just past the margin is the next step's start).
                if (found && distance <= best) continue;
                best = distance;
                chosenX = px;
                chosenY = py;
                found = true;
            }

            if (found) return true;
        }

        chosenX = chosenY = 0;
        return false;
    }

    /// <summary>
    /// Moves a waypoint of an RvR party route that is nearer than <see cref="Margin"/> to a big border. False, with the point untouched,
    /// when the zone is not listed, the point is in an exempt wall or far enough already, no point within <see cref="MaxMove"/> keeps the
    /// margin, the mesh has no ground close to it, or the ground is not clear to <paramref name="previous"/> and <paramref name="next"/>.
    /// </summary>
    public static bool TryKeepAway(Zone zone, IPathfindingMgr nav, Vector3 previous, Vector3 point, Vector3 next, out Vector3 kept)
    {
        kept = point;
        if (zone?.ZoneRegion == null || nav == null ||
            !Fields.Value.TryGetValue(zone.ID, out ZoneField field) || field.Region != zone.ZoneRegion.ID ||
            IsExempt(field, point.X, point.Y) || DistanceAt(field, point.X, point.Y) is not { } here || here >= Margin)
            return false;

        Interlocked.Increment(ref _tried);
        bool done = Move(field, zone, nav, previous, point, next, out kept);
        if (done) Interlocked.Increment(ref _moved);
        long tried = Interlocked.Read(ref _tried);
        if (tried % 1000 == 0)
            DOL.Logging.LoggerManager.Create(typeof(AutonomousFrontierBorder)).Info(
                $"FRONTIER_BORDER_MARGIN waypoints_near_border={tried} moved={Interlocked.Read(ref _moved)}");
        return done;
    }

    private static bool Move(ZoneField field, Zone zone, IPathfindingMgr nav, Vector3 previous, Vector3 point, Vector3 next, out Vector3 kept)
    {
        kept = point;
        if (!TryChoose((px, py) => DistanceAt(field, px, py), point.X, point.Y, out float x, out float y))
            return false;

        Vector3? onMesh = nav.GetClosestPoint(zone, new Vector3(x, y, point.Z), 96, 96, 4096, nav.DefaultFilters);
        if (onMesh is not { } ground ||
            Vector2.DistanceSquared(new Vector2(ground.X, ground.Y), new Vector2(x, y)) > ReprojectTolerance * ReprojectTolerance ||
            DistanceAt(field, ground.X, ground.Y) is not { } there || there < Margin)
            return false;

        // A moved waypoint is only kept when the walker can still go straight to it and from it: a contour that is not convex
        // must not end up between two waypoints.
        if (!nav.HasLineOfSight(zone, previous, ground, nav.DefaultFilters) || !nav.HasLineOfSight(zone, ground, next, nav.DefaultFilters))
            return false;

        kept = ground;
        return true;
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
            DOL.Logging.LoggerManager.Create(typeof(AutonomousFrontierBorder)).Info(
                $"FRONTIER_BORDER_LOADED zones={fields.Count} margin={Margin}");
            return fields;
        }
        catch (Exception exception)
        {
            DOL.Logging.LoggerManager.Create(typeof(AutonomousFrontierBorder)).Warn(
                "navmesh/border-field.json could not be read; the frontier routes keep no margin from the borders", exception);
            return new Dictionary<ushort, ZoneField>();
        }
    }
}
