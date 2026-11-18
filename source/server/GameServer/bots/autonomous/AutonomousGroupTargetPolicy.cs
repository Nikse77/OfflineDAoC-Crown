using System;
using System.Collections.Generic;

namespace DOL.GS
{
    /// <summary>Planning and recovery levels only; execution must not re-cap an assigned target.</summary>
    public static class AutonomousGroupTargetPolicy
    {
        public static int PreferredBonus(int groupSize) => Math.Clamp(groupSize, 2, 8) switch
        {
            <= 3 => 1,
            <= 6 => 2,
            _ => 3,
        };

        public static int PreferredLevel(int averageLevel, int groupSize, int wipePenalty = 0) =>
            Math.Max(1, averageLevel + PreferredBonus(groupSize) - Math.Max(0, wipePenalty));

        public static int PenaltyAfterWipe(int averageLevel, int groupSize, int oldPenalty, int selectedLevel)
        {
            int previousTarget = selectedLevel > 0 ? selectedLevel : PreferredLevel(averageLevel, groupSize, oldPenalty);
            return Math.Clamp(Math.Max(oldPenalty + 1,
                PreferredLevel(averageLevel, groupSize) - Math.Max(1, previousTarget - 1)), 0, 50);
        }

        // Exact preferred level first, then closest easier level. If repeated
        // deaths request a level below every XP-bearing mob, take the lowest
        // valid level available, never above the original size-based ceiling.
        // Caller has already applied realm, live-spawn, reachability and grey checks.
        public static int SelectAvailableLevel(IEnumerable<int> levels, int averageLevel, int groupSize, int wipePenalty = 0)
        {
            int preferred = PreferredLevel(averageLevel, groupSize, wipePenalty);
            int ceiling = PreferredLevel(averageLevel, groupSize);
            int best = 0;
            int lowest = int.MaxValue;
            foreach (int level in levels)
            {
                if (level < 1 || level > ceiling) continue;
                lowest = Math.Min(lowest, level);
                if (level <= preferred) best = Math.Max(best, level);
            }
            return best > 0 ? best : lowest == int.MaxValue ? 0 : lowest;
        }

        /// <summary>Up to this average level a group fights monsters one level below its average, never below 0 (level 0 monsters exist, owner 2026-11-17).</summary>
        public const int EasyEndLevel = 5;

        /// <summary>Up to this average level (after the easy levels) a group fights monsters of its own level (owner 2026-11-17).</summary>
        public const int RampStartLevel = 10;

        /// <summary>From this average level the group's window is the full one: +3 up to +bonus.</summary>
        public const int RampEndLevel = 30;

        /// <summary>0 up to <see cref="RampStartLevel"/>, rising evenly to 1 at <see cref="RampEndLevel"/>.</summary>
        public static double RampFactor(int averageLevel) =>
            Math.Clamp((averageLevel - RampStartLevel) / (double)(RampEndLevel - RampStartLevel), 0, 1);

        /// <summary>
        /// Owner 2026-11-17: the levels of the monsters a group of this average level may take, relative to its average. Up to level 10
        /// the monsters have the group's own level, then the difference grows evenly to the full window at level 30 (minimum
        /// +3, maximum +the rolled bonus, 3 to 10). 0.5 rounds up. Owner 2026-11-18: never more than
        /// <see cref="MaximumAboveAverage"/> levels above the group's average, whatever the roll.
        /// </summary>
        public static (int Minimum, int Maximum) LevelWindow(int averageLevel, int rolledBonus)
        {
            if (averageLevel <= EasyEndLevel)
            {
                int easy = Math.Max(0, averageLevel - 1);
                return (easy, easy);
            }

            double factor = RampFactor(averageLevel);
            int minimum = averageLevel + (int)Math.Round(3 * factor, MidpointRounding.AwayFromZero);
            int maximum = averageLevel + (int)Math.Round(Math.Clamp(rolledBonus, 3, 10) * factor, MidpointRounding.AwayFromZero);
            return (minimum, Math.Max(minimum, Math.Min(maximum, averageLevel + MaximumAboveAverage)));
        }

        /// <summary>Owner 2026-11-18: a PvE group's camp is never more than this many levels above the group's average.</summary>
        public const int MaximumAboveAverage = 3;

        /// <summary>The level one above the window is a fallback only while it stays within <see cref="MaximumAboveAverage"/>.</summary>
        private static bool OneAboveAllowed(int averageLevel, int windowMaximum) =>
            windowMaximum + 1 <= averageLevel + MaximumAboveAverage;

        /// <summary>
        /// A monster level that can be a PvE group's target: inside the window, or one level above it (taken only when nothing
        /// of the window exists, see <see cref="SelectPveGroupLevel"/>).
        /// </summary>
        public static bool IsInWindowOrOneAbove(int level, int averageLevel, int rolledBonus)
        {
            (int minimum, int maximum) = LevelWindow(averageLevel, rolledBonus);
            return level >= minimum && level <= maximum + (OneAboveAllowed(averageLevel, maximum) ? 1 : 0);
        }

        /// <summary>The result of <see cref="SelectPveGroupLevel"/> when no level fits.</summary>
        public const int NoLevel = -1;

        /// <summary>
        /// For a PvE group only (owner 2026-11-17): the highest level inside the window; with none, the level one above the window;
        /// with none either, <see cref="NoLevel"/> (level 0 is a real monster level). The RvR groups keep <see cref="SelectFixedEightManLevel"/>, unchanged.
        /// </summary>
        public static int SelectPveGroupLevel(IEnumerable<int> levels, int averageLevel, int rolledBonus)
        {
            (int minimum, int maximum) = LevelWindow(averageLevel, rolledBonus);
            int best = NoLevel;
            bool oneAbove = false;
            foreach (int level in levels ?? Array.Empty<int>())
            {
                if (level >= minimum && level <= maximum)
                    best = Math.Max(best, level);
                else if (level == maximum + 1 && OneAboveAllowed(averageLevel, maximum))
                    oneAbove = true;
            }
            return best >= 0 ? best : oneAbove ? maximum + 1 : NoLevel;
        }

        /// <summary>The window of the groups that are not PvE ones (the RvR parties): +3 up to +bonus (3 to 10), as it always was.</summary>
        public static int SelectFixedEightManLevel(IEnumerable<int> levels, int averageLevel, int rolledBonus)
        {
            int minimum = averageLevel + 3;
            int maximum = averageLevel + Math.Clamp(rolledBonus, 3, 10);
            int best = 0;
            foreach (int level in levels ?? Array.Empty<int>())
                if (level >= minimum && level <= maximum)
                    best = Math.Max(best, level);
            return best;
        }

    }
}
