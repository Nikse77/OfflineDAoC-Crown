using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DOL.Logging;

namespace DOL.GS;

/// <summary>
/// Owner 2026-12-16: shared unreachable-service skips that used to expire after 30 minutes now persist beside the
/// navmesh. The key includes the NPC position, and the entry carries the zone door fingerprint so a door change (or an
/// NPC moved by a GM, which changes the key) makes the service eligible again.
/// </summary>
public static class AutonomousUnreachableServiceStore
{
    public const int FileVersion = 1;
    public const string FileName = "unreachable-services.json";

    /// <summary>Wait before a save, so several skips found together are written once. Owner 2026-12-16: one hour; GameServer.Stop writes a pending save at once. Tests shorten it.</summary>
    public static int SaveDelayMilliseconds = 3_600_000;

    private static readonly Logger Log = LoggerManager.Create(typeof(AutonomousUnreachableServiceStore));
    private static readonly object Gate = new();
    private static readonly Dictionary<string, Entry> Memory = new();
    private static string _directory;
    private static int _saveScheduled;

    public sealed record Entry(string ServiceKey, string Name, ushort Region, int X, int Y, int Z, ushort Zone, string DoorFingerprint);

    private sealed class FileData
    {
        public int Version { get; set; }
        public string Stamp { get; set; }
        public EntryRow[] Entries { get; set; }
    }

    private sealed class EntryRow
    {
        public string ServiceKey { get; set; }
        public string Name { get; set; }
        public int Region { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public int Z { get; set; }
        public int Zone { get; set; }
        public string DoorFingerprint { get; set; }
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

    /// <summary>Pure: the file text for these entries under this navmesh stamp.</summary>
    public static string Serialize(string stamp, IEnumerable<Entry> entries) => JsonSerializer.Serialize(new FileData
    {
        Version = FileVersion,
        Stamp = stamp,
        Entries = entries.Select(entry => new EntryRow
        {
            ServiceKey = entry.ServiceKey,
            Name = entry.Name,
            Region = entry.Region,
            X = entry.X,
            Y = entry.Y,
            Z = entry.Z,
            Zone = entry.Zone,
            DoorFingerprint = entry.DoorFingerprint,
        }).ToArray(),
    });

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
                if (row == null || string.IsNullOrEmpty(row.ServiceKey) ||
                    row.Region < 0 || row.Region > ushort.MaxValue || row.Zone < 0 || row.Zone > ushort.MaxValue ||
                    string.IsNullOrEmpty(row.DoorFingerprint))
                    return false;
                parsed.Add(new Entry(row.ServiceKey, row.Name ?? string.Empty, (ushort)row.Region, row.X, row.Y, row.Z,
                    (ushort)row.Zone, row.DoorFingerprint));
            }
            entries = parsed;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Pure: true when the stored door fingerprint still matches the zone's current state.</summary>
    public static bool EntryMatches(Entry entry, ushort zoneId, string currentFingerprint) =>
        entry != null && entry.Zone == zoneId &&
        string.Equals(entry.DoorFingerprint, currentFingerprint, StringComparison.Ordinal);

    /// <summary>Remember a shared skip and schedule a save (no file write when the store is off).</summary>
    public static void Remember(string serviceKey, string name, ushort region, int x, int y, int z,
        ushort zone, string doorFingerprint)
    {
        if (string.IsNullOrEmpty(serviceKey) || string.IsNullOrEmpty(doorFingerprint)) return;
        lock (Gate)
            Memory[serviceKey] = new Entry(serviceKey, name ?? string.Empty, region, x, y, z, zone, doorFingerprint);
        ScheduleSave();
    }

    /// <summary>True when a stored shared skip still applies to this service and zone's current doors.</summary>
    public static bool IsSharedSkipped(string serviceKey, Zone zone)
    {
        if (string.IsNullOrEmpty(serviceKey) || zone == null) return false;
        Entry entry;
        lock (Gate)
            if (!Memory.TryGetValue(serviceKey, out entry)) return false;
        return EntryMatches(entry, zone.ID, NavigationDoorFingerprint.ForZone(zone));
    }

    /// <summary>Tests only: forget loaded/remembered entries.</summary>
    public static void Clear()
    {
        lock (Gate)
            Memory.Clear();
    }

    private static Entry[] Snapshot()
    {
        lock (Gate)
            return Memory.Values.ToArray();
    }

    /// <summary>Reads the saved skips into memory once at startup and logs every excluded service by name, region and position.</summary>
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
                        Memory[entry.ServiceKey] = entry;
                }
                Say(false, $"UNREACHABLE_SERVICE_STORE loaded services={entries.Count}");
                foreach (Entry entry in entries)
                    Say(false, $"UNREACHABLE_SERVICE_STORE excluded service=\"{entry.Name}\" region={entry.Region} at={entry.X},{entry.Y},{entry.Z} zone={entry.Zone}");
                return;
            }
            Say(false, "UNREACHABLE_SERVICE_STORE ignored: the file is damaged or was written for another navmesh or version; it will be rewritten");
        }
        catch (Exception exception)
        {
            Say(true, $"UNREACHABLE_SERVICE_STORE could not be read: {exception.Message}");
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
                Say(false, $"UNREACHABLE_SERVICE_STORE saved services={entries.Length}");
            }
            catch (Exception exception)
            {
                Say(true, $"UNREACHABLE_SERVICE_STORE could not be saved: {exception.Message}");
            }
        }
    }
}
