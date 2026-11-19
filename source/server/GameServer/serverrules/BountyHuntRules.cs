using System;

namespace DOL.GS
{
    /// <summary>
    /// The part of <see cref="BountyHunt"/> that needs nothing of the server (owner 2026-11-19): the dashboards read the same value of a
    /// victim from this file, linked into their project, so the WANTED tab and the game agree.
    /// </summary>
    public static partial class BountyHunt
    {
        /// <summary>The level of the killer and of the victim for a kill to count.</summary>
        public const int RequiredLevel = 50;

        /// <summary>A victim with a streak shorter than this is worth the base value only.</summary>
        public const int StreakThatRaisesTheValue = 2;

        /// <summary>A streak this long puts a character on the list of the most wanted.</summary>
        public const int StreakThatMakesWanted = 2;

        /// <summary>The value of a victim without a streak: 1 + level * 0.2, rounded down.</summary>
        public static int BaseValue(int level) => 1 + Math.Max(0, level) / 5;

        /// <summary>Whether a streak beats the best one so far; a streak that only ties it leaves the date of the first time.</summary>
        public static bool IsNewRecord(int streak, int best) => streak > best;

        /// <summary>What a victim of the level and the streak is worth in bounty points.</summary>
        public static long ValueOf(int level, int streak)
        {
            long baseValue = BaseValue(level);
            return streak < StreakThatRaisesTheValue ? baseValue : baseValue + streak * baseValue;
        }
    }
}
