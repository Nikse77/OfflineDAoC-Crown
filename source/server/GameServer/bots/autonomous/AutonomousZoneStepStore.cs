using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-08 ("la cache non si può rendere permanente per tutti i bot?"): a zone crossing is fixed ground, so the solved
    /// zone steps are kept for good instead of two minutes. Up to <see cref="Capacity"/> are kept in memory (about 25 MB); past it
    /// the least recently used tenth goes, never the whole table (it used to be cleared at 50,000: 14,949 entries three hours after a
    /// start on 2026-12-08). They are saved beside seams.json every <see cref="SaveIntervalMilliseconds"/> and read back at start;
    /// the file carries a fingerprint of the navmesh files and is ignored when the meshes change.
    /// </summary>
    public static class AutonomousZoneStepStore
    {
        private static readonly Logger Log = LoggerManager.Create(typeof(AutonomousZoneStepStore));

        public const int Capacity = 200_000;
        public const long SaveIntervalMilliseconds = 30 * 60_000;
        public const string FileName = "zonesteps.cache";
        private const string Header = "zonesteps v1";

        private static int _loaded, _trimming, _saving;
        private static long _nextSave;

        /// <summary>How many to drop when the store is over capacity: a tenth of it, so trimming is rare. Pure.</summary>
        public static int ExcessToDrop(int count, int capacity) => count <= capacity ? 0 : count - capacity + capacity / 10;

        public static string FilePath => Path.Combine(Path.GetDirectoryName(AutonomousZoneSeams.FilePath) ?? ".", FileName);

        /// <summary>The navmesh files' names, sizes and times: the saved steps belong to these meshes only.</summary>
        public static string Fingerprint()
        {
            string folder = Path.GetDirectoryName(AutonomousZoneSeams.FilePath);
            if (folder == null || !Directory.Exists(folder)) return null;
            var parts = Directory.EnumerateFiles(folder)
                .Where(file => !Path.GetFileName(file).StartsWith(FileName, StringComparison.OrdinalIgnoreCase))
                .OrderBy(file => file, StringComparer.OrdinalIgnoreCase)
                .Select(file => { var info = new FileInfo(file); return $"{info.Name}:{info.Length}:{info.LastWriteTimeUtc.Ticks}"; });
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|", parts))));
        }

        public static void EnsureLoaded<TKey>(ConcurrentDictionary<TKey, (AutonomousZoneBoundaryRouting.Step Step, long LastUsed)> steps)
            where TKey : notnull
        {
            if (Interlocked.Exchange(ref _loaded, 1) != 0) return;
            _nextSave = GameLoop.GameLoopTime + SaveIntervalMilliseconds;
            if (steps is not ConcurrentDictionary<(ushort, ushort, ushort, int, int, int, int, int, int),
                    (AutonomousZoneBoundaryRouting.Step Step, long LastUsed)> table) return;
            try
            {
                string path = FilePath;
                if (!File.Exists(path)) return;
                using var reader = new StreamReader(path);
                if (reader.ReadLine() != Header) return;
                string fingerprint = Fingerprint();
                if (fingerprint == null || reader.ReadLine() != fingerprint)
                {
                    if (Log.IsInfoEnabled) Log.Info($"AUTONOMOUS_ZONE_STEPS_LOADED count=0 reason=\"the navmesh files changed; the saved crossings are ignored\"");
                    return;
                }
                int count = 0;
                string line;
                while ((line = reader.ReadLine()) != null && count < Capacity)
                {
                    string[] f = line.Split(',');
                    if (f.Length != 15) continue;
                    var key = (ushort.Parse(f[0]), ushort.Parse(f[1]), ushort.Parse(f[2]), int.Parse(f[3]), int.Parse(f[4]), int.Parse(f[5]),
                        int.Parse(f[6]), int.Parse(f[7]), int.Parse(f[8]));
                    float F(int i) => float.Parse(f[i], CultureInfo.InvariantCulture);
                    var step = new AutonomousZoneBoundaryRouting.Step(new Vector3(F(9), F(10), F(11)), new Vector3(F(12), F(13), F(14)));
                    table.TryAdd(key, (step, 0));
                    count++;
                }
                if (Log.IsInfoEnabled) Log.Info($"AUTONOMOUS_ZONE_STEPS_LOADED count={count} file=\"{path}\"");
            }
            catch (Exception exception)
            {
                if (Log.IsWarnEnabled) Log.Warn($"AUTONOMOUS_ZONE_STEPS_LOADED count=0 reason=\"{exception.Message}\"");
            }
        }

        /// <summary>Past <see cref="Capacity"/> the least recently used steps go (a tenth of the store).</summary>
        public static void Trim<TKey>(ConcurrentDictionary<TKey, (AutonomousZoneBoundaryRouting.Step Step, long LastUsed)> steps)
            where TKey : notnull
        {
            int drop = ExcessToDrop(steps.Count, Capacity);
            if (drop <= 0 || Interlocked.Exchange(ref _trimming, 1) != 0) return;
            try
            {
                foreach (var key in steps.OrderBy(pair => pair.Value.LastUsed).Take(drop).Select(pair => pair.Key).ToArray())
                    steps.TryRemove(key, out _);
                if (Log.IsInfoEnabled) Log.Info($"AUTONOMOUS_ZONE_STEPS_TRIMMED dropped={drop} kept={steps.Count}");
            }
            finally { Volatile.Write(ref _trimming, 0); }
        }

        /// <summary>Failed searches expire; when their table is full only the expired ones go, then everything if none did.</summary>
        public static void DropExpired<TKey>(ConcurrentDictionary<TKey, long> failures, long now) where TKey : notnull
        {
            foreach (var pair in failures)
                if (pair.Value <= now) failures.TryRemove(pair.Key, out _);
            if (failures.Count > 50_000) failures.Clear();
        }

        /// <summary>Every <see cref="SaveIntervalMilliseconds"/>: log the count and write the file in the background.</summary>
        public static void MaybeSave(ConcurrentDictionary<(ushort, ushort, ushort, int, int, int, int, int, int),
            (AutonomousZoneBoundaryRouting.Step Step, long LastUsed)> steps, long now)
        {
            if (now < Volatile.Read(ref _nextSave)) return;
            Volatile.Write(ref _nextSave, now + SaveIntervalMilliseconds);
            if (Interlocked.Exchange(ref _saving, 1) != 0) return;
            var snapshot = steps.ToArray();
            Task.Run(() =>
            {
                try { Save(snapshot); }
                finally { Volatile.Write(ref _saving, 0); }
            });
        }

        private static void Save(KeyValuePair<(ushort, ushort, ushort, int, int, int, int, int, int),
            (AutonomousZoneBoundaryRouting.Step Step, long LastUsed)>[] snapshot)
        {
            try
            {
                string fingerprint = Fingerprint();
                if (fingerprint == null) return;
                string path = FilePath, temporary = path + ".tmp";
                using (var writer = new StreamWriter(temporary, false, new UTF8Encoding(false)))
                {
                    writer.WriteLine(Header);
                    writer.WriteLine(fingerprint);
                    foreach (var (key, value) in snapshot)
                    {
                        Vector3 a = value.Step.Inside, b = value.Step.Outside;
                        writer.WriteLine(string.Join(",", key.Item1, key.Item2, key.Item3, key.Item4, key.Item5, key.Item6, key.Item7,
                            key.Item8, key.Item9, F(a.X), F(a.Y), F(a.Z), F(b.X), F(b.Y), F(b.Z)));
                    }
                }
                File.Move(temporary, path, true);
                if (Log.IsInfoEnabled) Log.Info($"AUTONOMOUS_ZONE_STEPS_SAVED count={snapshot.Length} file=\"{path}\"");
            }
            catch (Exception exception)
            {
                if (Log.IsWarnEnabled) Log.Warn($"AUTONOMOUS_ZONE_STEPS_SAVED count=0 reason=\"{exception.Message}\"");
            }

            static string F(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);
        }
    }
}
