using System.Collections.Concurrent;
using System.Data.SQLite;
using System.IO;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace OfflineDaoc.Dashboard.Desktop.Web;

internal sealed partial class WebService
{
    /// <summary>Pixels of the client's zone image for one block of the grid (a 256 pixel image holds 8 blocks).</summary>
    public const int PixelsPerBlock = 32;

    private readonly object _worldGate = new();
    private (IReadOnlyList<ZoneInfo> Zones, IReadOnlyList<KeepSpot> Keeps)? _world;
    private readonly ConcurrentDictionary<int, byte[]?> _zoneImages = new();

    /// <summary>The zones and keeps of the world database, read once (they do not change while the dashboard runs).</summary>
    private (IReadOnlyList<ZoneInfo> Zones, IReadOnlyList<KeepSpot> Keeps) World()
    {
        lock (_worldGate)
        {
            if (_world != null) return _world.Value;
            var zones = new List<ZoneInfo>();
            var keeps = new List<KeepSpot>();
            using SQLiteConnection connection = Sql.OpenReadOnly(_install.Database);
            using (SQLiteCommand command = connection.CreateCommand())
            {
                command.CommandText = "SELECT ZoneID, RegionID, Name, OffsetX, OffsetY, Width, Height FROM Zones";
                using SQLiteDataReader reader = command.ExecuteReader();
                while (reader.Read())
                    zones.Add(new ZoneInfo(reader.GetInt32(0), reader.GetInt32(1), reader.GetString(2), reader.GetInt32(3), reader.GetInt32(4),
                        reader.GetInt32(5), reader.GetInt32(6)));
            }
            if (Sql.TableExists(connection, "Keep"))
            {
                using SQLiteCommand command = connection.CreateCommand();
                command.CommandText = "SELECT Region, X, Y FROM Keep";
                using SQLiteDataReader reader = command.ExecuteReader();
                while (reader.Read())
                    keeps.Add(new KeepSpot(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2)));
            }
            _world = (zones, keeps);
            return _world.Value;
        }
    }

    private static string ZoneImageAddress(int zoneId) => $"/api/v1/maps/zones/{zoneId}.png";

    /// <summary>The PNG of a zone's map from the game client's files, converted once; null when the client has no map for the zone.</summary>
    private byte[]? ZoneImage(int zoneId) => _zoneImages.GetOrAdd(zoneId, id =>
    {
        string folder = Path.Combine(_install.Runtime, "client-opendaoc", "app", "ui", "custom", "Maps");
        string path = Path.Combine(folder, $"z{id:000}.dds");
        try
        {
            return File.Exists(path) ? MapImage.DdsToPng(File.ReadAllBytes(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    });

    private MapsDto BuildMaps(Picture picture)
    {
        (IReadOnlyList<ZoneInfo> zones, IReadOnlyList<KeepSpot> keeps) = World();
        List<PlacedThing> things = (picture.Snapshot.MapPoints ?? [])
            .Select(point => new PlacedThing(point.Kind, point.Name, point.Realm, point.ClassName, point.Level, point.IsAlive, point.RegionId, point.X,
                point.Y))
            .ToList();
        List<WorldMap> maps = [.. WorldMaps.Realm(zones, keeps), .. WorldMaps.Places(zones, things)];
        var placed = new HashSet<PlacedThing>(ReferenceEqualityComparer.Instance);
        var result = new List<MapDto>();
        foreach (WorldMap map in maps)
        {
            var points = new List<MapPointDto>();
            foreach (PlacedThing thing in things)
            {
                if (WorldMaps.Position(map, thing) is not { } position) continue;
                placed.Add(thing);
                points.Add(new MapPointDto(thing.Kind, thing.Name, thing.Realm, thing.ClassName, thing.Level, thing.IsAlive, position.Column, position.Row));
            }
            result.Add(new MapDto(map.Id, map.Kind, map.Realm, map.Title, map.Columns, map.Rows,
                map.Zones.Select(zone => new MapZoneDto(zone.ZoneId, zone.Name, zone.OffsetX - map.OriginX, zone.OffsetY - map.OriginY,
                    zone.Width, zone.Height, ZoneImageAddress(zone.ZoneId))).ToList(), points));
        }
        return new MapsDto(picture.UpdatedUtc, PixelsPerBlock, result, things.Count - placed.Count);
    }

    private void MapMaps(RouteGroupBuilder api)
    {
        api.MapGet("/maps", () =>
        {
            Picture? picture = _picture.Current;
            if (picture == null) return NoPicture;
            try
            {
                return Json(BuildMaps(picture));
            }
            catch (Exception ex) when (ex is SQLiteException or IOException)
            {
                return Problem(StatusCodes.Status503ServiceUnavailable, "maps-unavailable", "The zones of the world could not be read.");
            }
        });

        api.MapGet("/maps/zones/{zoneId:int}.png", (int zoneId) =>
        {
            byte[]? image;
            try
            {
                if (!World().Zones.Any(zone => zone.ZoneId == zoneId)) return NotFound("No such zone.");
                image = ZoneImage(zoneId);
            }
            catch (Exception ex) when (ex is SQLiteException or IOException)
            {
                return Problem(StatusCodes.Status503ServiceUnavailable, "maps-unavailable", "The zones of the world could not be read.");
            }
            return image == null ? NotFound("The game client has no map of this zone.") : Results.File(image, "image/png");
        });
    }
}
