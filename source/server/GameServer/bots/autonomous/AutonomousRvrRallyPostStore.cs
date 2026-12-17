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
/// Owner 2026-12-16: rally posts proven from a fixed route origin are shared between bots and saved beside the navmesh.
/// A row carries the door fingerprints of the zones traversed from the landing to the post (or only the post zone when
/// there is no teleporter); up to three rows per key keep an older door state usable after a door is repaired.
/// </summary>
public static class AutonomousRvrRallyPostStore
{
    public const int FileVersion = 1;
    public const int MaxEntriesPerKey = 3;
    public const string FileName = "rvr-rally-posts.json";

    /// <summary>Wait before a save, so the posts of one rally are written together. Owner 2026-12-16: one hour; GameServer.Stop writes a pending save at once. Tests shorten it.</summary>
    public static int SaveDelayMilliseconds = 3_600_000;

    private static readonly Logger Log = LoggerManager.Create(typeof(AutonomousRvrRallyPostStore));
    private static readonly object Gate = new();
    private static readonly Dictionary<Key, List<Entry>> Memory = new();
    private static string _directory;
    private static int _saveScheduled;

    public readonly record struct Key(int KeepId, eRealm Attacker, eRealm Defender, eRealm BotRealm, int Slot, int Orientation);

    public readonly record struct ZonePrint(ushort Zone, string Fingerprint);

    public sealed record Entry(Key Key, Vector3 Point, ZonePrint[] Zones);

    private sealed class FileData
    {
        public int Version { get; set; }
        public int PostAlgorithmVersion { get; set; }
        public string Stamp { get; set; }
        public EntryRow[] Entries { get; set; }
    }

    private sealed class EntryRow
    {
        public int KeepId { get; set; }
        public int Attacker { get; set; }
        public int Defender { get; set; }
        public int BotRealm { get; set; }
        public int Slot { get; set; }
        public int Orientation { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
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

    /// <summary>Pure: the file text for these entries under this navmesh stamp.</summary>
    public static string Serialize(string stamp, IEnumerable<Entry> entries) => JsonSerializer.Serialize(new FileData
    {
        Version = FileVersion,
        PostAlgorithmVersion = AutonomousRvrRally.PostAlgorithmVersion,
        Stamp = stamp,
        Entries = entries.Select(ToRow).ToArray(),
    });

    private static EntryRow ToRow(Entry entry) => new()
    {
        KeepId = entry.Key.KeepId,
        Attacker = (int)entry.Key.Attacker,
        Defender = (int)entry.Key.Defender,
        BotRealm = (int)entry.Key.BotRealm,
        Slot = entry.Key.Slot,
        Orientation = entry.Key.Orientation,
        X = entry.Point.X,
        Y = entry.Point.Y,
        Z = entry.Point.Z,
        Zones = entry.Zones.Select(zone => new ZoneRow { Zone = zone.Zone, Fingerprint = zone.Fingerprint }).ToArray(),
    };

    /// <summary>Pure: the entries in a file text, or false when the file is damaged or belongs to another navmesh or rule.</summary>
    public static bool TryParse(string text, string stamp, out List<Entry> entries)
    {
        entries = new List<Entry>();
        try
        {
            FileData data = JsonSerializer.Deserialize<FileData>(text);
            if (data?.Entries == null || data.Version != FileVersion ||
                data.PostAlgorithmVersion != AutonomousRvrRally.PostAlgorithmVersion || data.Stamp != stamp)
                return false;
            var parsed = new List<Entry>();
            foreach (EntryRow row in data.Entries)
            {
                if (row == null || !double.IsFinite(row.X) || !double.IsFinite(row.Y) || !double.IsFinite(row.Z) ||
                    !float.IsFinite((float)row.X) || !float.IsFinite((float)row.Y) || !float.IsFinite((float)row.Z) ||
                    row.Zones == null || row.Zones.Length == 0)
                    return false;
                var zones = new List<ZonePrint>(row.Zones.Length);
                foreach (ZoneRow zone in row.Zones)
                {
                    if (zone == null || zone.Zone < 0 || zone.Zone > ushort.MaxValue || string.IsNullOrEmpty(zone.Fingerprint))
                        return false;
                    zones.Add(new ZonePrint((ushort)zone.Zone, zone.Fingerprint));
                }
                zones.Sort((a, b) => a.Zone.CompareTo(b.Zone));
                for (int i = 1; i < zones.Count; i++)
                    if (zones[i].Zone == zones[i - 1].Zone) return false;
                // Owner 2026-12-17: every row is kept here; LoadSaved applies the per-key limit key by key.
                // AddEntry on this one flat list kept only three posts of the whole file (385 saved, 3 loaded).
                parsed.Add(new Entry(
                    new Key(row.KeepId, (eRealm)row.Attacker, (eRealm)row.Defender, (eRealm)row.BotRealm, row.Slot, row.Orientation),
                    new Vector3((float)row.X, (float)row.Y, (float)row.Z), zones.ToArray()));
            }
            entries = parsed;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Pure: true when every zone fingerprint stored by the entry still matches the current door state.</summary>
    public static bool EntryMatches(Entry entry, Func<ushort, string> currentFingerprint)
    {
        if (entry?.Zones == null || entry.Zones.Length == 0 || currentFingerprint == null) return false;
        foreach (ZonePrint zone in entry.Zones)
            if (!string.Equals(zone.Fingerprint, currentFingerprint(zone.Zone), StringComparison.Ordinal)) return false;
        return true;
    }

    /// <summary>Puts a saved entry into a key's list, replacing the same zone fingerprints and keeping the newest three.</summary>
    public static void AddEntry(List<Entry> entries, Entry entry)
    {
        if (entries == null || entry?.Zones == null || entry.Zones.Length == 0) return;
        entries.RemoveAll(existing => SameZones(existing.Zones, entry.Zones));
        entries.Add(entry);
        if (entries.Count > MaxEntriesPerKey)
            entries.RemoveRange(0, entries.Count - MaxEntriesPerKey);
    }

    private static bool SameZones(ZonePrint[] first, ZonePrint[] second) =>
        first != null && second != null && first.Length == second.Length &&
        first.Zip(second).All(pair => pair.First.Zone == pair.Second.Zone &&
            string.Equals(pair.First.Fingerprint, pair.Second.Fingerprint, StringComparison.Ordinal));

    private static string CurrentZoneFingerprint(ushort zoneId) =>
        WorldMgr.Zones.TryGetValue(zoneId, out Zone zone) ? NavigationDoorFingerprint.ForZone(zone) : null;

    /// <summary>The saved point for this key whose zone fingerprints still match, or false.</summary>
    public static bool TryGet(Key key, out Vector3 point) => TryGet(key, CurrentZoneFingerprint, out point);

    /// <summary>Pure lookup against a supplied zone fingerprint source (used by tests and by the default lookup).</summary>
    public static bool TryGet(Key key, Func<ushort, string> currentFingerprint, out Vector3 point)
    {
        Entry[] candidates;
        lock (Gate)
        {
            if (!Memory.TryGetValue(key, out List<Entry> entries) || entries.Count == 0)
            {
                point = default;
                return false;
            }
            candidates = entries.ToArray();
        }
        for (int i = candidates.Length - 1; i >= 0; i--)
        {
            if (!EntryMatches(candidates[i], currentFingerprint)) continue;
            point = candidates[i].Point;
            return true;
        }
        point = default;
        return false;
    }

    /// <summary>Shares a successful post and schedules a save; failures are never stored.</summary>
    public static void Remember(Key key, Vector3 point, IEnumerable<ZonePrint> zones)
    {
        ZonePrint[] prints = (zones ?? Enumerable.Empty<ZonePrint>())
            .Where(zone => !string.IsNullOrEmpty(zone.Fingerprint))
            .GroupBy(zone => zone.Zone)
            .Select(group => group.First())
            .OrderBy(zone => zone.Zone)
            .ToArray();
        if (prints.Length == 0) return;
        lock (Gate)
        {
            if (!Memory.TryGetValue(key, out List<Entry> entries))
            {
                entries = new List<Entry>();
                Memory[key] = entries;
            }
            AddEntry(entries, new Entry(key, point, prints));
        }
        ScheduleSave();
    }

    private static Entry[] Snapshot()
    {
        lock (Gate)
            return Memory.Values.SelectMany(entries => entries).ToArray();
    }

    /// <summary>Reads the saved posts into memory once at startup. Door matching is checked when a post is used.</summary>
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
                    {
                        if (!Memory.TryGetValue(entry.Key, out List<Entry> bucket))
                        {
                            bucket = new List<Entry>();
                            Memory[entry.Key] = bucket;
                        }
                        AddEntry(bucket, entry);
                    }
                }
                Say(false, $"RVR_RALLY_POST_STORE loaded posts={entries.Count}");
                return;
            }
            Say(false, "RVR_RALLY_POST_STORE ignored: the file is damaged or was written for another navmesh, post algorithm or version; it will be rewritten");
        }
        catch (Exception exception)
        {
            Say(true, $"RVR_RALLY_POST_STORE could not be read: {exception.Message}");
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
                Say(false, $"RVR_RALLY_POST_STORE saved posts={entries.Length}");
            }
            catch (Exception exception)
            {
                Say(true, $"RVR_RALLY_POST_STORE could not be saved: {exception.Message}");
            }
        }
    }
}
