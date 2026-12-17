using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-17: DOL.GS.Spell was 22-25% of all allocations (230-270 MB/min) and the type-only
    /// allocation sampling cannot tell who creates them. Every <see cref="SampleEvery"/>th Spell made
    /// (constructor, Copy or Clone) records its callers; SERVER_MEMORY prints the totals and the busiest
    /// call sites. Diagnostics only: no game behaviour depends on it.
    /// </summary>
    public static class SpellAllocationSampler
    {
        public const int SampleEvery = 50_000;
        public const int FramesPerSite = 6;
        private const int MaxSites = 256;

        private static readonly object Sync = new();
        private static readonly Dictionary<string, int> Sites = new();
        private static long _made;

        public static void Note()
        {
            if (Interlocked.Increment(ref _made) % SampleEvery != 0)
                return;
            string site = Describe(new StackTrace(2, false));
            lock (Sync)
            {
                if (Sites.Count < MaxSites || Sites.ContainsKey(site))
                    Sites[site] = Sites.GetValueOrDefault(site) + 1;
            }
        }

        /// <summary>The first callers outside Spell itself, nearest first, joined with " < ".</summary>
        public static string Describe(StackTrace trace)
        {
            var names = new List<string>(FramesPerSite);
            foreach (StackFrame frame in trace.GetFrames())
            {
                var method = frame?.GetMethod();
                if (method == null) continue;
                string type = method.DeclaringType?.Name ?? "?";
                if (names.Count == 0 && (type == nameof(Spell) || type == nameof(SpellAllocationSampler))) continue;
                names.Add(type + "." + method.Name);
                if (names.Count == FramesPerSite) break;
            }
            return names.Count == 0 ? "?" : string.Join(" < ", names);
        }

        /// <summary>Spells made since the last report, the samples taken and the busiest sites; resets the sites.</summary>
        public static string TakeReport()
        {
            long made = Interlocked.Exchange(ref _made, 0);
            KeyValuePair<string, int>[] top;
            int samples;
            lock (Sync)
            {
                samples = Sites.Values.Sum();
                top = Sites.OrderByDescending(pair => pair.Value).Take(8).ToArray();
                Sites.Clear();
            }
            var text = new StringBuilder();
            text.Append("made=").Append(made).Append(" samples=").Append(samples).Append(" sites=\"");
            text.Append(string.Join(" | ", top.Select(pair => pair.Value + "x " + pair.Key)));
            text.Append('"');
            return text.ToString();
        }
    }
}
