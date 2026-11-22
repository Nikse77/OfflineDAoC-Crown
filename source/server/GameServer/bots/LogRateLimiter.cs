using System;
using System.Collections.Generic;

namespace DOL.GS
{
    /// <summary>
    /// Keeps a repeated diagnostic to one line per key and window. The caller logs the line that
    /// <see cref="Allow"/> returns true for and appends <see cref="SuppressedSuffix"/>; the other
    /// occurrences are counted and reported with the next allowed line.
    /// </summary>
    public sealed class LogRateLimiter
    {
        private readonly object _sync = new();
        private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

        /// <summary>
        /// True when this key may be logged now. <paramref name="suppressed"/> is the number of
        /// occurrences skipped since the previous allowed line (0 on the first line).
        /// </summary>
        public bool Allow(string key, long nowTick, long windowMilliseconds, out int suppressed)
        {
            suppressed = 0;
            if (string.IsNullOrEmpty(key) || windowMilliseconds <= 0)
                return true;

            lock (_sync)
            {
                if (!_entries.TryGetValue(key, out Entry entry))
                {
                    _entries[key] = new Entry(nowTick + windowMilliseconds);
                    return true;
                }

                if (nowTick >= entry.NextAllowedTick)
                {
                    suppressed = entry.Suppressed;
                    _entries[key] = new Entry(nowTick + windowMilliseconds);
                    return true;
                }

                entry.Suppressed++;
                _entries[key] = entry;
                return false;
            }
        }

        /// <summary>Appends the count of skipped occurrences, when there are any.</summary>
        public static string SuppressedSuffix(int suppressed) =>
            suppressed > 0 ? $" suppressed={suppressed}" : string.Empty;

        public void Clear()
        {
            lock (_sync)
                _entries.Clear();
        }

        private struct Entry
        {
            public long NextAllowedTick;
            public int Suppressed;

            public Entry(long nextAllowedTick)
            {
                NextAllowedTick = nextAllowedTick;
                Suppressed = 0;
            }
        }
    }
}
