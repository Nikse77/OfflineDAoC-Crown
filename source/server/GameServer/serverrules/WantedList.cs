using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;

namespace DOL.GS
{
    /// <summary>One of the most wanted: a level 50 on a streak of deathblows and what it is worth in bounty points.</summary>
    public sealed record WantedEntry(string Name, eRealm Realm, string ClassName, bool IsBot, int Streak, long Value, bool Online, string Zone);

    /// <summary>
    /// Owner 2026-11-19: the ten most wanted, by the bounty points they are worth (the same list as the WANTED tab of the dashboards):
    /// level 50 players and gamebots on a streak of at least <see cref="BountyHunt.StreakThatMakesWanted"/> deathblows. A player who is
    /// offline stays on it; a character online is read live, the rest from the database.
    /// </summary>
    public static class WantedList
    {
        public const int Size = 10;

        /// <summary>The first <paramref name="size"/> entries, the most valuable first, then the longest streak, then by name.</summary>
        public static IReadOnlyList<WantedEntry> Rank(IEnumerable<WantedEntry> entries, int size = Size) => entries
            .OrderByDescending(entry => entry.Value).ThenByDescending(entry => entry.Streak)
            .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .Take(size).ToList();

        /// <summary>The list as it stands now.</summary>
        public static IReadOnlyList<WantedEntry> Current()
        {
            var entries = new Dictionary<string, WantedEntry>(StringComparer.OrdinalIgnoreCase);

            foreach (DbCoreCharacter character in DOLDB<DbCoreCharacter>.SelectObjects(DB.Column("KillStreak").IsGreaterOrEqualTo(BountyHunt.StreakThatMakesWanted)))
            {
                if (character.Level != BountyHunt.RequiredLevel)
                    continue;
                entries[$"p:{character.Name}"] = new WantedEntry(character.Name, (eRealm)character.Realm, ClassNameOf(character.Class), false,
                    character.KillStreak, BountyHunt.ValueOf(character.Level, character.KillStreak), false,
                    WorldMgr.GetRegion((ushort)character.Region)?.Description ?? $"Region {character.Region}");
            }

            foreach (GamePlayer player in ClientService.Instance.GetPlayers())
            {
                string key = $"p:{player.Name}";
                if (player.Level == BountyHunt.RequiredLevel && player.KillStreak >= BountyHunt.StreakThatMakesWanted)
                    entries[key] = new WantedEntry(player.Name, player.Realm, player.CharacterClass?.Name ?? string.Empty, false, player.KillStreak,
                        BountyHunt.ValueOf(player.Level, player.KillStreak), true, ZoneOf(player));
                else
                    entries.Remove(key);
            }

            foreach (OfflineWorldBotRecord record in DOLDB<OfflineWorldBotRecord>.SelectObjects(DB.Column("KillStreak").IsGreaterOrEqualTo(BountyHunt.StreakThatMakesWanted)))
            {
                if (record.IsRetired || record.Level != BountyHunt.RequiredLevel)
                    continue;
                entries[$"b:{record.BotId}"] = new WantedEntry(record.Name, (eRealm)record.Realm, record.ClassName, true, record.KillStreak,
                    BountyHunt.ValueOf(record.Level, record.KillStreak), record.IsOnline, record.ZoneName ?? string.Empty);
            }

            foreach (GameBot bot in AutonomousBotRegistry.Snapshot())
            {
                OfflineWorldBotRecord record = bot.PersistentRecord;
                if (record == null)
                    continue;
                string key = $"b:{record.BotId}";
                if (bot.Level == BountyHunt.RequiredLevel && record.KillStreak >= BountyHunt.StreakThatMakesWanted)
                    entries[key] = new WantedEntry(bot.Name, bot.Realm, record.ClassName, true, record.KillStreak,
                        BountyHunt.ValueOf(bot.Level, record.KillStreak), true, ZoneOf(bot));
                else
                    entries.Remove(key);
            }

            return Rank(entries.Values);
        }

        /// <summary>
        /// The lines of the text window of /wanted: a header, one line per entry (and the place under it), a note for the one who asked.
        /// The window does not use a fixed width font, so the columns are separated by bars and not aligned.
        /// </summary>
        public static List<string> WindowLines(IReadOnlyList<WantedEntry> wanted, DateTime now, string note)
        {
            var lines = new List<string>
            {
                $"Updated {now:yyyy-MM-dd HH:mm} (server time)",
                $"Level {BountyHunt.RequiredLevel}, on a streak of {BountyHunt.StreakThatMakesWanted}+ deathblows; most valuable first",
                string.Empty,
            };

            if (wanted.Count == 0)
                lines.Add("Nobody is on the list.");

            for (int i = 0; i < wanted.Count; i++)
            {
                WantedEntry entry = wanted[i];
                lines.Add($"#{i + 1} | {entry.Name} ({entry.ClassName}, {GlobalConstants.RealmToName(entry.Realm)}) | " +
                          $"{entry.Value:N0} BP | {entry.Streak} kills");
                string place = string.IsNullOrEmpty(entry.Zone) ? "unknown place" : entry.Zone;
                lines.Add($"      {place}{(entry.Online ? string.Empty : " (offline)")}");
            }

            lines.Add(string.Empty);
            lines.Add(note);
            return lines;
        }

        /// <summary>What the window says to the one who asked: their place on the list, or their own streak.</summary>
        public static string NoteFor(IReadOnlyList<WantedEntry> wanted, string playerName, int playerStreak)
        {
            for (int i = 0; i < wanted.Count; i++)
                if (!wanted[i].IsBot && string.Equals(wanted[i].Name, playerName, StringComparison.OrdinalIgnoreCase))
                    return $"You are number {i + 1} on the list.";

            return playerStreak > 0
                ? $"You are not on the list: your streak is {playerStreak} (from {BountyHunt.StreakThatMakesWanted} you are)."
                : "You are not on the list: you have no streak.";
        }

        private static string ClassNameOf(int classId) =>
            ScriptMgr.FindCharacterClass(classId)?.Name ?? string.Empty;

        private static string ZoneOf(GameLiving living) => living.CurrentZone?.Description ?? living.CurrentRegion?.Description ?? string.Empty;
    }
}
