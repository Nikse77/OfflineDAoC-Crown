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
/// Owner 2026-12-16: verified service approaches (merchants, trainers, Realm Exchange) are shared between bots and saved
/// beside the navmesh. The key includes the service, the NPC position, the radius, the clear-sight requirement and the
/// calculation method (normal resolver or Jordheim hotspot). Each entry carries the door fingerprint of the NPC's zone.
/// </summary>
public static class AutonomousServiceApproachStore
{
    public const int FileVersion = 1;
    public const string FileName = "service-approaches.json";

    public enum Method
    {
        Normal,
        JordheimHotspot,
    }

    /// <summary>Wait before a save, so approaches found together are written once. Owner 2026-12-16: one hour; GameServer.Stop writes a pending save at once. Tests shorten it.</summary>
    public static int SaveDelayMilliseconds = 3_600_000;

    private static readonly Logger Log = LoggerManager.Create(typeof(AutonomousServiceApproachStore));
    private static readonly object Gate = new();
    private static readonly Dictionary<Key, Entry> Memory = new();
    private static string _directory;
    private static int _saveScheduled;

    public readonly record struct Key(string ServiceId, int X, int Y, int Z, int Radius, bool ClearSight, Method Method);

    public sealed record Entry(Key Key, ushort Zone, string DoorFingerprint, Vector3 Point);

    private sealed class FileData
    {
        public int Version { get; set; }
        public string Stamp { get; set; }
        public EntryRow[] Entries { get; set; }
    }

    private sealed class EntryRow
    {
        public string ServiceId { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public int Z { get; set; }
        public int Radius { get; set; }
        public bool ClearSight { get; set; }
        public int Method { get; set; }
        public int Zone { get; set; }
        public string DoorFingerprint { get; set; }
        public double PointX { get; set; }
        public double PointY { get; set; }
        public double PointZ { get; set; }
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

    /// <summary>The shared key used by the trainer selection and trainer visit flows.</summary>
    public static Key TrainerKey(string serviceId, int x, int y, int z) =>
        new(serviceId, x, y, z, 280, false, Method.Normal);

    /// <summary>Pure: the file text for these entries under this navmesh stamp.</summary>
    public static string Serialize(string stamp, IEnumerable<Entry> entries) => JsonSerializer.Serialize(new FileData
    {
        Version = FileVersion,
        Stamp = stamp,
        Entries = entries.Select(ToRow).ToArray(),
    });

    private static EntryRow ToRow(Entry entry) => new()
    {
        ServiceId = entry.Key.ServiceId,
        X = entry.Key.X,
        Y = entry.Key.Y,
        Z = entry.Key.Z,
        Radius = entry.Key.Radius,
        ClearSight = entry.Key.ClearSight,
        Method = (int)entry.Key.Method,
        Zone = entry.Zone,
        DoorFingerprint = entry.DoorFingerprint,
        PointX = entry.Point.X,
        PointY = entry.Point.Y,
        PointZ = entry.Point.Z,
    };

    /// <summary>Pure: the entries in a file text, or false when the file is damaged or belongs to another navmesh or version.</summary>
    public static bool TryParse(string text, string stamp, out List<Entry> entries)
    {
        entries = new List<Entry>();
        try
        {
            FileData data = JsonSerializer.Deserialize<FileData>(text);
            if (data?.Entries == null || data.Version != FileVersion || data.Stamp != stamp) return false;
            var parsed = new List<Entry>(data.Entries.Length);
            foreach (EntryRow row in data.Entries)
            {
                if (row == null || string.IsNullOrEmpty(row.ServiceId) || row.Zone < 0 || row.Zone > ushort.MaxValue ||
                    string.IsNullOrEmpty(row.DoorFingerprint) ||
                    !double.IsFinite(row.PointX) || !double.IsFinite(row.PointY) || !double.IsFinite(row.PointZ) ||
                    !float.IsFinite((float)row.PointX) || !float.IsFinite((float)row.PointY) || !float.IsFinite((float)row.PointZ) ||
                    !Enum.IsDefined(typeof(Method), row.Method))
                    return false;
                parsed.Add(new Entry(
                    new Key(row.ServiceId, row.X, row.Y, row.Z, row.Radius, row.ClearSight, (Method)row.Method),
                    (ushort)row.Zone, row.DoorFingerprint,
                    new Vector3((float)row.PointX, (float)row.PointY, (float)row.PointZ)));
            }
            entries = parsed;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Pure: true when the entry's zone door fingerprint still matches the current state.</summary>
    public static bool EntryMatches(Entry entry, Func<ushort, string> currentFingerprint) =>
        entry != null && currentFingerprint != null &&
        string.Equals(entry.DoorFingerprint, currentFingerprint(entry.Zone), StringComparison.Ordinal);

    private static string CurrentZoneFingerprint(ushort zoneId) =>
        WorldMgr.Zones.TryGetValue(zoneId, out Zone zone) ? NavigationDoorFingerprint.ForZone(zone) : null;

    /// <summary>The shared approach for this key when its zone door fingerprint still matches.</summary>
    public static bool TryGet(Key key, out Vector3 point) => TryGet(key, CurrentZoneFingerprint, out point);

    /// <summary>Pure lookup against a supplied zone fingerprint source (used by tests and by the default lookup).</summary>
    public static bool TryGet(Key key, Func<ushort, string> currentFingerprint, out Vector3 point)
    {
        Entry entry;
        lock (Gate)
        {
            if (!Memory.TryGetValue(key, out entry))
            {
                point = default;
                return false;
            }
        }
        if (!EntryMatches(entry, currentFingerprint))
        {
            point = default;
            return false;
        }
        point = entry.Point;
        return true;
    }

    /// <summary>Shares a successful approach and schedules a save; failures are never stored.</summary>
    public static void Remember(Key key, Zone zone, Vector3 point)
    {
        if (zone == null || string.IsNullOrEmpty(key.ServiceId)) return;
        string fingerprint = NavigationDoorFingerprint.ForZone(zone);
        if (string.IsNullOrEmpty(fingerprint)) return;
        Remember(key, zone.ID, fingerprint, point);
    }

    /// <summary>Stores an approach with an explicit zone fingerprint (used by tests and by the zone overload).</summary>
    public static void Remember(Key key, ushort zone, string doorFingerprint, Vector3 point)
    {
        if (string.IsNullOrEmpty(key.ServiceId) || string.IsNullOrEmpty(doorFingerprint)) return;
        lock (Gate)
            Memory[key] = new Entry(key, zone, doorFingerprint, point);
        ScheduleSave();
    }

    private static Entry[] Snapshot()
    {
        lock (Gate)
            return Memory.Values.ToArray();
    }

    /// <summary>Reads the saved approaches into memory once at startup. Door matching is checked when an approach is used.</summary>
    public static void LoadSaved()
    {
        string directory = _directory;
        if (directory == null) return;
        string path = Path.Combine(directory, FileName);
        try
        {
            if (!File.Exists(path)) return;
            string stamp = AutonomousNavmeshFingerprint.Compute(directory);
            if (stamp != null && TryParse(File.ReadAllText(path), stamp, out List<Entry> entries))
            {
                lock (Gate)
                {
                    Memory.Clear();
                    foreach (Entry entry in entries)
                        Memory[entry.Key] = entry;
                }
                Say(false, $"SERVICE_APPROACH_STORE loaded posts={entries.Count}");
                return;
            }
            Say(false, "SERVICE_APPROACH_STORE ignored: the file is damaged or was written for another navmesh or version; it will be rewritten");
        }
        catch (Exception exception)
        {
            Say(true, $"SERVICE_APPROACH_STORE could not be read: {exception.Message}");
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
                Entry[] entries = Snapshot();
                string path = Path.Combine(directory, FileName);
                string temporary = path + ".tmp";
                File.WriteAllText(temporary, Serialize(stamp, entries), new UTF8Encoding(false));
                File.Move(temporary, path, true);
                Say(false, $"SERVICE_APPROACH_STORE saved posts={entries.Length}");
            }
            catch (Exception exception)
            {
                Say(true, $"SERVICE_APPROACH_STORE could not be saved: {exception.Message}");
            }
        }
    }
}
