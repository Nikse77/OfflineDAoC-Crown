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
/// Owner 2026-12-16: staging keep-anchor connectivity saved beside the navmesh. Entries are keyed by region, keep position
/// and the 32-unit point cell, and carry the zone door fingerprint so a door change invalidates the answer until the state
/// returns.
/// </summary>
public static class AutonomousStagingAnchorStore
{
    public const int FileVersion = 1;
    public const string FileName = "staging-anchors.json";

    /// <summary>Wait before a save, so anchors checked together are written once. Owner 2026-12-16: one hour; GameServer.Stop writes a pending save at once. Tests shorten it.</summary>
    public static int SaveDelayMilliseconds = 3_600_000;

    private static readonly Logger Log = LoggerManager.Create(typeof(AutonomousStagingAnchorStore));
    private static readonly object Gate = new();
    private static readonly Dictionary<Key, Entry> Memory = new();
    private static string _directory;
    private static int _saveScheduled;

    public readonly record struct Key(ushort Region, int KeepX, int KeepY, int KeepZ, int CellX, int CellY);

    public sealed record Entry(Key Key, bool Connected, ushort Zone, string DoorFingerprint);

    private sealed class FileData
    {
        public int Version { get; set; }
        public string Stamp { get; set; }
        public EntryRow[] Entries { get; set; }
    }

    private sealed class EntryRow
    {
        public int Region { get; set; }
        public int KeepX { get; set; }
        public int KeepY { get; set; }
        public int KeepZ { get; set; }
        public int CellX { get; set; }
        public int CellY { get; set; }
        public bool Connected { get; set; }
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
            Region = entry.Key.Region,
            KeepX = entry.Key.KeepX,
            KeepY = entry.Key.KeepY,
            KeepZ = entry.Key.KeepZ,
            CellX = entry.Key.CellX,
            CellY = entry.Key.CellY,
            Connected = entry.Connected,
            Zone = entry.Zone,
            DoorFingerprint = entry.DoorFingerprint,
        }).ToArray(),
    });

    /// <summary>Pure: entries in a file text, or false when the file is damaged or belongs to another navmesh or version.</summary>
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
                if (row == null || row.Region < 0 || row.Region > ushort.MaxValue ||
                    row.Zone < 0 || row.Zone > ushort.MaxValue || string.IsNullOrEmpty(row.DoorFingerprint))
                    return false;
                parsed.Add(new Entry(new Key((ushort)row.Region, row.KeepX, row.KeepY, row.KeepZ, row.CellX, row.CellY),
                    row.Connected, (ushort)row.Zone, row.DoorFingerprint));
            }
            entries = parsed;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Pure: true when the entry's zone and door fingerprint still match.</summary>
    public static bool EntryMatches(Entry entry, ushort zone, string currentFingerprint) =>
        entry != null && entry.Zone == zone &&
        string.Equals(entry.DoorFingerprint, currentFingerprint, StringComparison.Ordinal);

    public static bool TryGet(Key key, Zone zone, out bool connected) =>
        TryGet(key, id => zone != null && id == zone.ID ? NavigationDoorFingerprint.ForZone(zone) : null, out connected);

    /// <summary>Pure lookup against a supplied zone fingerprint source.</summary>
    public static bool TryGet(Key key, Func<ushort, string> currentFingerprint, out bool connected)
    {
        Entry entry;
        lock (Gate)
        {
            if (!Memory.TryGetValue(key, out entry))
            {
                connected = false;
                return false;
            }
        }
        if (!EntryMatches(entry, entry.Zone, currentFingerprint?.Invoke(entry.Zone)))
        {
            connected = false;
            return false;
        }
        connected = entry.Connected;
        return true;
    }

    public static void Remember(Key key, Zone zone, bool connected)
    {
        if (zone == null) return;
        string fingerprint = NavigationDoorFingerprint.ForZone(zone);
        if (string.IsNullOrEmpty(fingerprint)) return;
        Remember(key, zone.ID, fingerprint, connected);
    }

    /// <summary>Stores an anchor result explicitly (tests and the zone overload).</summary>
    public static void Remember(Key key, ushort zone, string doorFingerprint, bool connected)
    {
        if (string.IsNullOrEmpty(doorFingerprint)) return;
        lock (Gate)
            Memory[key] = new Entry(key, connected, zone, doorFingerprint);
        ScheduleSave();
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

    /// <summary>Reads the saved anchor connectivity answers into memory once at startup; doors are checked when used.</summary>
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
                Say(false, $"STAGING_ANCHOR_STORE loaded anchors={entries.Count}");
                return;
            }
            Say(false, "STAGING_ANCHOR_STORE ignored: the file is damaged or was written for another navmesh or version; it will be rewritten");
        }
        catch (Exception exception)
        {
            Say(true, $"STAGING_ANCHOR_STORE could not be read: {exception.Message}");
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
                Say(false, $"STAGING_ANCHOR_STORE saved anchors={entries.Length}");
            }
            catch (Exception exception)
            {
                Say(true, $"STAGING_ANCHOR_STORE could not be saved: {exception.Message}");
            }
        }
    }
}
