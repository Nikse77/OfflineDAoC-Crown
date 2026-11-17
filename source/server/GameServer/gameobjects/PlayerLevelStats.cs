using System;
using System.Collections.Generic;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-17: the attribute points of the levels (GamePlayer.OnLevelUp: from level 6 on, +1 a level to the primary stat, +1
    /// every 2 levels to the secondary, +1 every 3 to the tertiary). A level 50 Paladin reached 50 with /level50 and kept only its
    /// creation points: after every raise of the level the points the level-up did not give are given. Pure.
    /// </summary>
    public static class PlayerLevelStats
    {
        /// <summary>The points a character gains going from <paramref name="fromLevel"/> to <paramref name="toLevel"/>.</summary>
        public static Dictionary<eStat, int> Gains(int fromLevel, int toLevel, eStat primary, eStat secondary, eStat tertiary)
        {
            var gains = new Dictionary<eStat, int>();
            void Add(eStat stat)
            {
                if (stat == eStat.UNDEFINED) return;
                gains[stat] = gains.GetValueOrDefault(stat) + 1;
            }

            for (int level = toLevel; level > Math.Max(fromLevel, 5); level--)
            {
                Add(primary);
                if ((level - 6) % 2 == 0) Add(secondary);
                if ((level - 6) % 3 == 0) Add(tertiary);
            }
            return gains;
        }

        /// <summary>The points still to give: what the levels are due minus what the stat rose by. Never negative.</summary>
        public static int Missing(int due, int rose) => Math.Max(0, due - rose);
    }
}
