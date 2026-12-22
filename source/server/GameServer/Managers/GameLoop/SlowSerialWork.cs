using System.Reflection;
using DOL.Logging;
using DOL.Timing;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-22: names the slow step of an NpcService tick: the serial work before the AI turns, which every bot
    /// waits for, the update of the brain list, and all the AI turns together. SERVER_STALL knows only the single turns:
    /// stalls of 5-6 s after a start had no cause in the log. A step of
    /// <see cref="SlowMilliseconds"/> or more writes one SERVER_SLOW_STEP line; a slow inner step is also inside the line
    /// of the step around it.
    /// </summary>
    public static class SlowSerialWork
    {
        private static readonly Logger Log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        public const long SlowMilliseconds = 250;

        public static long Start() => MonotonicTime.NowMs;

        public static bool IsSlow(long startedAt) => IsSlow(startedAt, MonotonicTime.NowMs);

        public static bool IsSlow(long startedAt, long now) => now - startedAt >= SlowMilliseconds;

        /// <summary>Ends a step, logs it when it was slow, and returns the start of the next one.</summary>
        public static long Lap(string step, long startedAt)
        {
            long now = MonotonicTime.NowMs;
            if (IsSlow(startedAt, now) && Log.IsWarnEnabled)
                Log.Warn($"SERVER_SLOW_STEP ms={now - startedAt} step=\"{step}\"");
            return now;
        }
    }
}
