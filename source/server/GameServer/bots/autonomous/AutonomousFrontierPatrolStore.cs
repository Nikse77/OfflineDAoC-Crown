using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DOL.Logging;

namespace DOL.GS;

/// <summary>
/// Owner 2026-12-16: frontier patrol points and positive route checks saved beside the navmesh. Both carry the door
/// fingerprints of their zones; only positive route answers are persisted, negatives stay in RAM with their 10-minute
/// expiry. Ambush route entries are capped per area, keeping the most recent ones.
/// </summary>
public static class AutonomousFrontierPatrolStore
{
    public const int FileVersion = 1;
    public const int MaxRoutesPerAmbushArea = 512;
    public const string FileName = "frontier-patrol.json";

    /// <summary>Wait before a save, so checks and points made together are written once. Owner 2026-12-16: one hour; GameServer.Stop writes a pending save at once. Tests shorten it.</summary>
    public static int SaveDelayMilliseconds = 3_600_000;

    private static readonly Logger Log = LoggerManager.Create(typeof(AutonomousFrontierPatrolStore));
    private static readonly object Gate = new();
    private static readonly Dictionary<(ushort Region, ushort Zone), PointEntry> Points = new();
    private static readonly Dictionary<RouteKey, RouteEntry> Routes = new();
    private static string _directory;
    private static int _saveScheduled;

    public readonly record struct ZonePrint(ushort Zone, string Fingerprint);

    public readonly record struct RouteKey(ushort Region, int Realm, ushort StartZone, ushort Zone, int Index, long StartCell);

    public sealed record PointEntry(ushort Region, ushort Zone, ushort ActualZone, int FrontierStart, Vector3[] Points, ZonePrint[] Zones);

    public sealed record RouteEntry(ushort Region, int Realm, ushort StartZone, ushort Zone, int Index, long StartCell,
        Vector3 Point, ZonePrint[] Zones, long UpdatedUtcTicks);

    private sealed class FileData
    {
        public int Version { get; set; }
        public string Stamp { get; set; }
        public PointRow[] Points { get; set; }
        public RouteRow[] Routes { get; set; }
    }

    private sealed class PointRow
    {
        public int Region { get; set; }
        public int Zone { get; set; }
        public int ActualZone { get; set; }
        public int FrontierStart { get; set; }
        public Point3Row[] Points { get; set; }
        public ZoneRow[] Zones { get; set; }
    }

    private sealed class Point3Row
    {
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
    }

    private sealed class RouteRow
    {
        public int Region { get; set; }
        public int Realm { get; set; }
        public int StartZone { get; set; }
        public int Zone { get; set; }
        public int Index { get; set; }
        public long StartCell { get; set; }
        public float PointX { get; set; }
        public float PointY { get; set; }
        public float PointZ { get; set; }
        public long UpdatedUtcTicks { get; set; }
        public ZoneRow[] Zones { get; set; }
    }

    private sealed class ZoneRow
    {
        public int Zone { get; set; }
        public string Fingerprint { get; set; }
    }

    private static void Say(bool warning, string message)
    {
        try
        {
            if (warning) Log.Warn(message);
            else Log.Info(message);
        }
        catch (Exception)
        {
        }
    }

    /// <summary>Turns the store on for the navmesh folder (the server calls it once at startup); null or a missing folder turns it off.</summary>
    public static void Configure(string navmeshDirectory) =>
        _directory = !string.IsNullOrWhiteSpace(navmeshDirectory) && Directory.Exists(navmeshDirectory) ? navmeshDirectory : null;

    /// <summary>Pure: only a positive route answer with at least one zone fingerprint is written to disk.</summary>
    public static bool ShouldPersistRouteAnswer(bool ok, bool hasZones) => ok && hasZones;

    /// <summary>Pure: the stored zone fingerprints still match the current door state.</summary>
    public static bool EntryMatches(ZonePrint[] zones, Func<ushort, string> currentFingerprint)
    {
        if (zones == null || zones.Length == 0 || currentFingerprint == null) return false;
        foreach (ZonePrint zone in zones)
            if (!string.Equals(zone.Fingerprint, currentFingerprint(zone.Zone), StringComparison.Ordinal)) return false;
        return true;
    }

    private static ZonePrint[] NormalizeZones(IEnumerable<ZonePrint> zones) =>
        (zones ?? Enumerable.Empty<ZonePrint>())
            .Where(zone => !string.IsNullOrEmpty(zone.Fingerprint))
            .GroupBy(zone => zone.Zone)
            .Select(group => group.First())
            .OrderBy(zone => zone.Zone)
            .ToArray();

    /// <summary>Pure: the file text for these entries under this navmesh stamp.</summary>
    public static string Serialize(string stamp, IEnumerable<PointEntry> points, IEnumerable<RouteEntry> routes) =>
        JsonSerializer.Serialize(new FileData
        {
            Version = FileVersion,
            Stamp = stamp,
            Points = (points ?? Enumerable.Empty<PointEntry>()).Select(point => new PointRow
            {
                Region = point.Region,
                Zone = point.Zone,
                ActualZone = point.ActualZone,
                FrontierStart = point.FrontierStart,
                Points = point.Points.Select(p => new Point3Row { X = p.X, Y = p.Y, Z = p.Z }).ToArray(),
                Zones = point.Zones.Select(zone => new ZoneRow { Zone = zone.Zone, Fingerprint = zone.Fingerprint }).ToArray(),
            }).ToArray(),
            Routes = (routes ?? Enumerable.Empty<RouteEntry>()).Select(route => new RouteRow
            {
                Region = route.Region,
                Realm = route.Realm,
                StartZone = route.StartZone,
                Zone = route.Zone,
                Index = route.Index,
                StartCell = route.StartCell,
                PointX = route.Point.X,
                PointY = route.Point.Y,
                PointZ = route.Point.Z,
                UpdatedUtcTicks = route.UpdatedUtcTicks,
                Zones = route.Zones.Select(zone => new ZoneRow { Zone = zone.Zone, Fingerprint = zone.Fingerprint }).ToArray(),
            }).ToArray(),
        });

    /// <summary>Pure: entries in a file text, or false when the file is damaged or belongs to another navmesh or version.</summary>
    public static bool TryParse(string text, string stamp, out List<PointEntry> points, out List<RouteEntry> routes)
    {
        points = new List<PointEntry>();
        routes = new List<RouteEntry>();
        try
        {
            FileData data = JsonSerializer.Deserialize<FileData>(text);
            if (data == null || data.Version != FileVersion || data.Stamp != stamp)
                return false;
            var parsedPoints = new List<PointEntry>();
            foreach (PointRow row in data.Points ?? Array.Empty<PointRow>())
            {
                if (row == null || row.Region < 0 || row.Region > ushort.MaxValue || row.Zone < 0 || row.Zone > ushort.MaxValue ||
                    row.ActualZone < 0 || row.ActualZone > ushort.MaxValue || row.Points == null || row.Points.Length == 0 ||
                    row.Zones == null || row.Zones.Length == 0 || row.FrontierStart < 0)
                    return false;
                if (!TryZones(row.Zones, out ZonePrint[] zonePrints)) return false;
                var list = new List<Vector3>(row.Points.Length);
                foreach (Point3Row p in row.Points)
                {
                    if (p == null || !float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z)) return false;
                    list.Add(new Vector3(p.X, p.Y, p.Z));
                }
                parsedPoints.Add(new PointEntry((ushort)row.Region, (ushort)row.Zone, (ushort)row.ActualZone,
                    row.FrontierStart, list.ToArray(), zonePrints));
            }
            var parsedRoutes = new List<RouteEntry>();
            // A negative Index is a keep anchor route (-1 - anchor, AutonomousRvrPatrolPoints.AnchorReachable): valid.
            foreach (RouteRow row in data.Routes ?? Array.Empty<RouteRow>())
            {
                if (row == null || row.Region < 0 || row.Region > ushort.MaxValue || row.StartZone < 0 || row.StartZone > ushort.MaxValue ||
                    row.Zone < 0 || row.Zone > ushort.MaxValue || !(row.Realm is >= 0 and <= byte.MaxValue && Enum.IsDefined(typeof(eRealm), (byte)row.Realm)) ||
                    !float.IsFinite(row.PointX) || !float.IsFinite(row.PointY) || !float.IsFinite(row.PointZ) ||
                    row.Zones == null || row.Zones.Length == 0 || !TryZones(row.Zones, out ZonePrint[] zonePrints))
                    return false;
                parsedRoutes.Add(new RouteEntry((ushort)row.Region, row.Realm, (ushort)row.StartZone, (ushort)row.Zone,
                    row.Index, row.StartCell, new Vector3(row.PointX, row.PointY, row.PointZ), zonePrints, row.UpdatedUtcTicks));
            }
            points = parsedPoints;
            routes = parsedRoutes;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool TryZones(ZoneRow[] rows, out ZonePrint[] zones)
    {
        zones = Array.Empty<ZonePrint>();
        var list = new List<ZonePrint>(rows.Length);
        foreach (ZoneRow zone in rows)
        {
            if (zone == null || zone.Zone < 0 || zone.Zone > ushort.MaxValue || string.IsNullOrEmpty(zone.Fingerprint))
                return false;
            list.Add(new ZonePrint((ushort)zone.Zone, zone.Fingerprint));
        }
        list.Sort((a, b) => a.Zone.CompareTo(b.Zone));
        for (int i = 1; i < list.Count; i++)
            if (list[i].Zone == list[i - 1].Zone) return false;
        zones = list.ToArray();
        return true;
    }

    /// <summary>Stores a built zone/ambush point list and schedules a save.</summary>
    public static void RememberPoints(PointEntry entry)
    {
        if (entry == null || entry.Region == 0 && entry.Zone == 0 || entry.Points == null || entry.Points.Length == 0) return;
        ZonePrint[] zones = NormalizeZones(entry.Zones);
        if (zones.Length == 0) return;
        lock (Gate)
            Points[(entry.Region, entry.Zone)] = entry with { Zones = zones };
        ScheduleSave();
    }

    /// <summary>Stores a positive route answer and schedules a save; callers never pass negative answers.</summary>
    public static void RememberRoute(RouteEntry entry)
    {
        if (entry == null || entry.Zones == null || entry.Zones.Length == 0) return;
        ZonePrint[] zones = NormalizeZones(entry.Zones);
        if (!ShouldPersistRouteAnswer(true, zones.Length > 0)) return;
        var key = new RouteKey(entry.Region, entry.Realm, entry.StartZone, entry.Zone, entry.Index, entry.StartCell);
        long updated = entry.UpdatedUtcTicks > 0 ? entry.UpdatedUtcTicks : DateTime.UtcNow.Ticks;
        lock (Gate)
        {
            Routes[key] = entry with { Zones = zones, UpdatedUtcTicks = updated };
            PruneAmbushRoutesLocked();
        }
        ScheduleSave();
    }

    /// <summary>Discards all indexed route answers of a zone whose patrol points are about to change.</summary>
    public static void ForgetPointRoutes(ushort region, ushort zone)
    {
        bool changed = false;
        lock (Gate)
        {
            foreach (RouteKey key in Routes.Keys
                         .Where(key => key.Region == region && key.Zone == zone && key.Index >= 0).ToArray())
            {
                Routes.Remove(key);
                changed = true;
            }
        }
        if (changed) ScheduleSave();
    }

    private static void PruneAmbushRoutesLocked()
    {
        foreach (var group in Routes.Values
                     .Where(route => AutonomousRvrAmbushAreas.IsAmbushPointsZone(route.Zone))
                     .GroupBy(route => (route.Region, route.Zone))
                     .Where(group => group.Count() > MaxRoutesPerAmbushArea)
                     .ToArray())
        {
            foreach (RouteEntry drop in group.OrderByDescending(route => route.UpdatedUtcTicks).Skip(MaxRoutesPerAmbushArea).ToArray())
                Routes.Remove(new RouteKey(drop.Region, drop.Realm, drop.StartZone, drop.Zone, drop.Index, drop.StartCell));
        }
    }

    public static PointEntry[] PointsSnapshot()
    {
        lock (Gate)
            return Points.Values.ToArray();
    }

    public static RouteEntry[] RoutesSnapshot()
    {
        lock (Gate)
            return Routes.Values.ToArray();
    }

    /// <summary>Tests only: forget loaded/remembered entries.</summary>
    public static void Clear()
    {
        lock (Gate)
        {
            Points.Clear();
            Routes.Clear();
        }
    }

    /// <summary>Reads the saved points and positive route answers into memory once at startup.</summary>
    public static void LoadSaved()
    {
        string directory = _directory;
        if (directory == null) return;
        string path = Path.Combine(directory, FileName);
        try
        {
            if (!File.Exists(path)) return;
            string stamp = AutonomousNavmeshFingerprint.Compute(directory);
            if (stamp != null && TryParse(File.ReadAllText(path), stamp, out List<PointEntry> points, out List<RouteEntry> routes))
            {
                lock (Gate)
                {
                    Points.Clear();
                    Routes.Clear();
                    foreach (PointEntry point in points) Points[(point.Region, point.Zone)] = point;
                    foreach (RouteEntry route in routes)
                        Routes[new RouteKey(route.Region, route.Realm, route.StartZone, route.Zone, route.Index, route.StartCell)] = route;
                    PruneAmbushRoutesLocked();
                }
                Say(false, $"FRONTIER_PATROL_STORE loaded points={points.Count} routes={routes.Count}");
                return;
            }
            Say(false, "FRONTIER_PATROL_STORE ignored: the file is damaged or was written for another navmesh or version; it will be rewritten");
        }
        catch (Exception exception)
        {
            Say(true, $"FRONTIER_PATROL_STORE could not be read: {exception.Message}");
        }
    }

    /// <summary>Saves in the background, one temporary file and a replace, one save at a time waiting.</summary>
    public static void ScheduleSave()
    {
        string directory = _directory;
        if (directory == null || Interlocked.Exchange(ref _saveScheduled, 1) == 1) return;
        Task.Run(async () =>
        {
            await Task.Delay(SaveDelayMilliseconds).ConfigureAwait(false);
            SaveNow();
        });
    }

    private static readonly object SaveGate = new();

    /// <summary>
    /// Writes a pending save at once (owner 2026-12-16): GameServer.Stop calls it, so the hour-long wait loses nothing
    /// on a normal stop. Nothing happens when no save is pending.
    /// </summary>
    public static void SaveNow()
    {
        string directory = _directory;
        if (directory == null || Interlocked.Exchange(ref _saveScheduled, 0) == 0) return;
        lock (SaveGate)
        {
            try
            {
                string stamp = AutonomousNavmeshFingerprint.Compute(directory);
                if (stamp == null) return;
                PointEntry[] points = PointsSnapshot();
                RouteEntry[] routes = RoutesSnapshot();
                string path = Path.Combine(directory, FileName);
                string temporary = path + ".tmp";
                File.WriteAllText(temporary, Serialize(stamp, points, routes), new UTF8Encoding(false));
                File.Move(temporary, path, true);
                Say(false, $"FRONTIER_PATROL_STORE saved points={points.Length} routes={routes.Length}");
            }
            catch (Exception exception)
            {
                Say(true, $"FRONTIER_PATROL_STORE could not be saved: {exception.Message}");
            }
        }
    }
}
