using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-17: the last ten /checkbot results are kept in logs/checkbot-last10.txt (newest first), so they can be read later.
    /// </summary>
    public static class AutonomousBotCheckHistory
    {
        public const int Capacity = 10;
        private const string FileName = "checkbot-last10.txt";
        private static readonly Logger Log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly object Sync = new();
        private static readonly LinkedList<string> Entries = new();

        public static void Record(GameClient asker, GameBot bot, IReadOnlyList<string> lines)
        {
            string entry = Format(DateTime.Now, asker?.Player?.Name, bot.Name, lines);
            lock (Sync)
            {
                Push(Entries, entry);
                try
                {
                    string folder = Path.Combine(AppContext.BaseDirectory, "logs");
                    Directory.CreateDirectory(folder);
                    File.WriteAllText(Path.Combine(folder, FileName), string.Join(Environment.NewLine, Entries));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log.Warn($"CHECKBOT_HISTORY_NOT_SAVED {ex.GetType().Name}: {ex.Message}");
                }
            }
        }

        /// <summary>One saved entry: a header line with the time, the asker and the bot, then the check itself. Pure.</summary>
        public static string Format(DateTime when, string asker, string bot, IEnumerable<string> lines) =>
            $"===== {when:yyyy-MM-dd HH:mm:ss}  {bot}  (asked by {asker ?? "?"}) ====={Environment.NewLine}" +
            string.Join(Environment.NewLine, lines) + Environment.NewLine;

        /// <summary>Newest first; the oldest entries beyond the capacity are dropped. Pure.</summary>
        public static void Push(LinkedList<string> entries, string entry)
        {
            entries.AddFirst(entry);
            while (entries.Count > Capacity) entries.RemoveLast();
        }
    }
}
