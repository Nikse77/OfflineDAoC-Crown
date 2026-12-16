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
/// Owner 2026-12-16: stable-route candidates saved beside the navmesh per region and realm, guarded by the network
/// signature (active masters, tickets and ticket routes) and the door fingerprints of the candidate zones.
/// </summary>
public static class AutonomousStableCandidateStore
{
    public const int FileVersion = 1;
    public const string FileName = "stable-candidates.json";

    /// <summary>Wait before a save, so several regions found together are written once. Owner 2026-12-16: one hour; GameServer.Stop writes a pending save at once. Tests shorten it.</summary>
    public static int SaveDelayMilliseconds = 3_600_000;

    private static readonly Logger Log = LoggerManager.Create(typeof(AutonomousStableCandidateStore));
    private static readonly object Gate = new();
    private static readonly Dictionary<(ushort Region, eRealm Realm), Entry> Memory = new();
    private static string _directory;
    private static int _saveScheduled;

    public readonly record struct ZonePrint(ushort Zone, string Fingerprint);

    public sealed record StoredCandidate(
        string MasterId,
        string TicketId,
        int EndX,
        int EndY,
        int EndZ,
        double RideSeconds,
        float BoardingX,
        float BoardingY,
        float BoardingZ,
        float InteractionX,
        float InteractionY,
        float InteractionZ);

    public sealed record Entry(ushort Region, eRealm Realm, string Signature, ZonePrint[] Zones, StoredCandidate[] Candidates);

    private sealed class FileData
    {
        public int Version { get; set; }
        public string Stamp { get; set; }
        public EntryRow[] Entries { get; set; }
    }

    private sealed class EntryRow
    {
        public int Region { get; set; }
        public int Realm { get; set; }
        public string Signature { get; set; }
        public ZoneRow[] Zones { get; set; }
        public CandidateRow[] Candidates { get; set; }
    }

    private sealed class ZoneRow
    {
        public int Zone { get; set; }
        public string Fingerprint { get; set; }
    }

    private sealed class CandidateRow
    {
        public string MasterId { get; set; }
        public string TicketId { get; set; }
        public int EndX { get; set; }
        public int EndY { get; set; }
        public int EndZ { get; set; }
        public double RideSeconds { get; set; }
        public float BoardingX { get; set; }
        public float BoardingY { get; set; }
        public float BoardingZ { get; set; }
        public float InteractionX { get; set; }
        public float InteractionY { get; set; }
        public float InteractionZ { get; set; }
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
            Region = entry.Region,
            Realm = (int)entry.Realm,
            Signature = entry.Signature,
            Zones = entry.Zones.Select(zone => new ZoneRow { Zone = zone.Zone, Fingerprint = zone.Fingerprint }).ToArray(),
            Candidates = entry.Candidates.Select(candidate => new CandidateRow
            {
                MasterId = candidate.MasterId,
                TicketId = candidate.TicketId,
                EndX = candidate.EndX,
                EndY = candidate.EndY,
                EndZ = candidate.EndZ,
                RideSeconds = candidate.RideSeconds,
                BoardingX = candidate.BoardingX,
                BoardingY = candidate.BoardingY,
                BoardingZ = candidate.BoardingZ,
                InteractionX = candidate.InteractionX,
                InteractionY = candidate.InteractionY,
                InteractionZ = candidate.InteractionZ,
            }).ToArray(),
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
                if (row == null || row.Region < 0 || row.Region > ushort.MaxValue || !(row.Realm is >= 0 and <= byte.MaxValue && Enum.IsDefined(typeof(eRealm), (byte)row.Realm)) ||
                    string.IsNullOrEmpty(row.Signature) || row.Zones == null || row.Candidates == null)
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
                var candidates = new List<StoredCandidate>(row.Candidates.Length);
                foreach (CandidateRow candidate in row.Candidates)
                {
                    if (candidate == null || string.IsNullOrEmpty(candidate.MasterId) || string.IsNullOrEmpty(candidate.TicketId) ||
                        !double.IsFinite(candidate.RideSeconds) || candidate.RideSeconds <= 0 ||
                        !float.IsFinite(candidate.BoardingX) || !float.IsFinite(candidate.BoardingY) || !float.IsFinite(candidate.BoardingZ) ||
                        !float.IsFinite(candidate.InteractionX) || !float.IsFinite(candidate.InteractionY) || !float.IsFinite(candidate.InteractionZ))
                        return false;
                    candidates.Add(new StoredCandidate(candidate.MasterId, candidate.TicketId, candidate.EndX, candidate.EndY, candidate.EndZ,
                        candidate.RideSeconds, candidate.BoardingX, candidate.BoardingY, candidate.BoardingZ,
                        candidate.InteractionX, candidate.InteractionY, candidate.InteractionZ));
                }
                parsed.Add(new Entry((ushort)row.Region, (eRealm)row.Realm, row.Signature, zones.ToArray(), candidates.ToArray()));
            }
            entries = parsed;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Pure: true when every stored candidate-zone door fingerprint still matches.</summary>
    public static bool EntryMatches(Entry entry, Func<ushort, string> currentFingerprint)
    {
        if (entry?.Zones == null || entry.Zones.Length == 0 || currentFingerprint == null) return false;
        foreach (ZonePrint zone in entry.Zones)
            if (!string.Equals(zone.Fingerprint, currentFingerprint(zone.Zone), StringComparison.Ordinal)) return false;
        return true;
    }

    public static bool TryGet(ushort region, eRealm realm, out Entry entry)
    {
        lock (Gate)
            return Memory.TryGetValue((region, realm), out entry);
    }

    /// <summary>Stores a region's candidate list and schedules a save.</summary>
    public static void Remember(ushort region, eRealm realm, string signature, IEnumerable<ZonePrint> zones,
        IEnumerable<StoredCandidate> candidates)
    {
        if (string.IsNullOrEmpty(signature)) return;
        StoredCandidate[] list = candidates?.ToArray() ?? Array.Empty<StoredCandidate>();
        if (list.Length == 0) return;
        ZonePrint[] prints = (zones ?? Enumerable.Empty<ZonePrint>())
            .Where(zone => !string.IsNullOrEmpty(zone.Fingerprint))
            .GroupBy(zone => zone.Zone)
            .Select(group => group.First())
            .OrderBy(zone => zone.Zone)
            .ToArray();
        if (prints.Length == 0) return;
        lock (Gate)
            Memory[(region, realm)] = new Entry(region, realm, signature, prints, list);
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

    /// <summary>Reads the saved candidates into memory once at startup; signature and door checks happen on first use.</summary>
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
                        Memory[(entry.Region, entry.Realm)] = entry;
                }
                Say(false, $"STABLE_CANDIDATES_STORE loaded regions={entries.Count} candidates={entries.Sum(entry => entry.Candidates.Length)}");
                return;
            }
            Say(false, "STABLE_CANDIDATES_STORE ignored: the file is damaged or was written for another navmesh or version; it will be rewritten");
        }
        catch (Exception exception)
        {
            Say(true, $"STABLE_CANDIDATES_STORE could not be read: {exception.Message}");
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
                Say(false, $"STABLE_CANDIDATES_STORE saved regions={entries.Length} candidates={entries.Sum(entry => entry.Candidates.Length)}");
            }
            catch (Exception exception)
            {
                Say(true, $"STABLE_CANDIDATES_STORE could not be saved: {exception.Message}");
            }
        }
    }
}
