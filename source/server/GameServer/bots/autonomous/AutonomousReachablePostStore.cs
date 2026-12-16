using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DOL.Logging;

namespace DOL.GS;

/// <summary>
/// The muster posts <see cref="AutonomousReachablePost.ResolveFromBorders"/> has proven, kept in a file next to the navmesh
/// (navmesh/muster-posts.json) so a restart does not prove them again (owner 2026-11-12: each post costs 0.4-0.8 s on the game
/// thread, and the same keep, border points and verdict came back every time). The file is derived data: it is only used when
/// the algorithm version and the stamp of the navmesh folder match what wrote it, otherwise it is ignored and rewritten.
/// </summary>
public static class AutonomousReachablePostStore
{
    /// <summary>Raise it whenever the way a post is chosen changes, so the old answers are dropped.</summary>
    public const int AlgorithmVersion = 1;

    public const string FileName = "muster-posts.json";

    /// <summary>Wait before a save, so the posts of one rally are written together. Owner 2026-12-16: one hour; GameServer.Stop writes a pending save at once. Tests shorten it.</summary>
    public static int SaveDelayMilliseconds = 3_600_000;

    private static readonly Logger Log = LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
    private static string _directory; // null: nothing is read or written (unit tests, tools)
    private static int _saveScheduled;

    /// <summary>One proven post: the key <see cref="AutonomousReachablePost"/> uses and the point chosen.</summary>
    public readonly record struct Entry(ushort Region, ushort Zone, int Realm, int X, int Y, float PostX, float PostY, float PostZ);

    private sealed class FileData
    {
        public int Version { get; set; }
        public string Stamp { get; set; }
        public double[][] Posts { get; set; }
    }

    // A log line never changes what the store does (and the test fixtures run with no logger initialised).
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

    /// <summary>Pure: the file text for these posts under this stamp.</summary>
    public static string Serialize(string stamp, IEnumerable<Entry> entries) => JsonSerializer.Serialize(new FileData
    {
        Version = AlgorithmVersion,
        Stamp = stamp,
        Posts = entries.Select(e => new double[] { e.Region, e.Zone, e.Realm, e.X, e.Y, e.PostX, e.PostY, e.PostZ }).ToArray(),
    });

    /// <summary>Pure: the posts in a file text, or false when it is damaged, from another algorithm version or another navmesh.</summary>
    public static bool TryParse(string text, string stamp, out List<Entry> entries)
    {
        entries = new List<Entry>();
        try
        {
            FileData data = JsonSerializer.Deserialize<FileData>(text);
            if (data?.Posts == null || data.Version != AlgorithmVersion || data.Stamp != stamp) return false;
            var parsed = new List<Entry>(data.Posts.Length);
            foreach (double[] row in data.Posts)
            {
                if (row == null || row.Length != 8 || row.Any(value => !double.IsFinite(value))) return false;
                if (row[0] < 0 || row[0] > ushort.MaxValue || row[1] < 0 || row[1] > ushort.MaxValue) return false;
                parsed.Add(new Entry((ushort)row[0], (ushort)row[1], (int)row[2], (int)row[3], (int)row[4],
                    (float)row[5], (float)row[6], (float)row[7]));
            }

            entries = parsed;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Pure: one stamp for a set of files (name, length, last write), the same whatever the order they are listed in.</summary>
    public static string Stamp(IEnumerable<(string Name, long Length, long WriteTicks)> files)
    {
        var text = new StringBuilder();
        foreach (var file in files.OrderBy(file => file.Name, StringComparer.Ordinal))
            text.Append(file.Name).Append('|').Append(file.Length).Append('|').Append(file.WriteTicks).Append('\n');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    /// <summary>The stamp of a navmesh folder: the shared fingerprint of its base navmesh files.</summary>
    public static string DirectoryStamp(string directory) => AutonomousNavmeshFingerprint.Compute(directory);

    /// <summary>The posts saved for the current navmesh; empty when the store is off, the file is missing or it does not match.</summary>
    public static IReadOnlyList<Entry> LoadSaved()
    {
        string directory = _directory;
        if (directory == null) return Array.Empty<Entry>();
        string path = Path.Combine(directory, FileName);
        try
        {
            if (!File.Exists(path)) return Array.Empty<Entry>();
            if (TryParse(File.ReadAllText(path), DirectoryStamp(directory), out List<Entry> entries))
            {
                Say(false, $"MUSTER_POST_STORE loaded posts={entries.Count}");
                return entries;
            }

            Say(false, "MUSTER_POST_STORE ignored: the file is damaged or was written for another navmesh or algorithm version; it will be rewritten");
        }
        catch (Exception exception)
        {
            Say(true, $"MUSTER_POST_STORE could not be read: {exception.Message}");
        }

        return Array.Empty<Entry>();
    }

    /// <summary>
    /// Writes the posts soon, off the game thread and in one go (a temporary file, then a replace). One save at a time is waiting; posts
    /// added meanwhile go into it. A failure is logged and never reaches the game.
    /// </summary>
    public static void ScheduleSave(Func<IReadOnlyList<Entry>> snapshot)
    {
        string directory = _directory;
        if (directory == null) return;
        _pendingSnapshot = snapshot;
        if (Interlocked.Exchange(ref _saveScheduled, 1) == 1) return;
        Task.Run(async () =>
        {
            await Task.Delay(SaveDelayMilliseconds).ConfigureAwait(false);
            SaveNow();
        });
    }

    private static volatile Func<IReadOnlyList<Entry>> _pendingSnapshot;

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
                Func<IReadOnlyList<Entry>> snapshot = _pendingSnapshot;
                IReadOnlyList<Entry> entries = snapshot == null ? Array.Empty<Entry>() : snapshot();
                string text = Serialize(DirectoryStamp(directory), entries);
                string path = Path.Combine(directory, FileName);
                string temporary = path + ".tmp";
                File.WriteAllText(temporary, text);
                File.Move(temporary, path, true);
                Say(false, $"MUSTER_POST_STORE saved posts={entries.Count}");
            }
            catch (Exception exception)
            {
                Say(true, $"MUSTER_POST_STORE could not be saved: {exception.Message}");
            }
        }
    }
}
