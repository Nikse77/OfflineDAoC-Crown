using System;

namespace DOL.GS
{
    /// <summary>One timing rule for real players and NPC-backed playerbots.
    /// Standing and combat use the native property values; resting uses the fixed
    /// 7.5%/3-second tick and ignores native bonuses.</summary>
    public static class ClassicRestRegeneration
    {
        /// <summary>Owner 2026-12-03: resting/sitting out of combat uses one fixed
        /// tick for every resource: 7.5% of the maximum every 3 seconds. The first
        /// tick is after 3 seconds; native buffs and items do not increase it.</summary>
        public const int RestTickIntervalMilliseconds = 3000;
        public const double RestTickPercent = 7.5;

        public static int RestTickAmount(int maximum) =>
            Math.Max(1, (int) Math.Ceiling(maximum * RestTickPercent / 100.0));

        // Standing/combat timing. Resting uses RestTickIntervalMilliseconds.
        public static int HealthAndPowerInterval(bool sitting, bool inCombat)
        {
            return (6 - (sitting ? 3 : 0) + (inCombat ? 8 : 0) - (sitting && inCombat ? 1 : 0)) * 1000;
        }

        public static int BaseEndurancePerTick(bool inCombat, bool moving)
        {
            return inCombat || moving ? 0 : 1;
        }
    }
}
