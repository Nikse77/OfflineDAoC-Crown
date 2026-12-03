using System;

namespace DOL.GS
{
    /// <summary>One timing rule for real players and NPC-backed playerbots.
    /// Standing and combat use the native property values; resting uses the fixed
    /// 7.5% step (the first three ticks 3 seconds apart, then 1 second apart) and
    /// ignores native bonuses.</summary>
    public static class ClassicRestRegeneration
    {
        /// <summary>Owner 2026-12-03: resting/sitting out of combat uses one fixed
        /// amount for every resource: 7.5% of the maximum. The first three ticks are
        /// 3 seconds apart; the rest are 1 second apart. Native buffs and items do
        /// not increase the amount.</summary>
        public const int RestTickIntervalMilliseconds = 3000;
        public const int FastRestTickIntervalMilliseconds = 1000;
        public const int SlowRestTickCount = 3;
        public const double RestTickPercent = 7.5;

        public static int RestTickAmount(int maximum) =>
            Math.Max(1, (int) Math.Ceiling(maximum * RestTickPercent / 100.0));

        /// <summary>Owner 2026-12-03: the first three resting ticks keep the 3-second
        /// cadence; from the fourth tick the remaining 7.5% steps are one second apart.
        /// <paramref name="completedRestTicks"/> counts the ticks already applied.</summary>
        public static int RestTickInterval(int completedRestTicks) =>
            completedRestTicks < SlowRestTickCount
                ? RestTickIntervalMilliseconds
                : FastRestTickIntervalMilliseconds;

        /// <summary>Health and power keep the old 10-second sitting-in-combat interval;
        /// out of combat they follow the ramped resting cadence.</summary>
        public static int HealthAndPowerRestInterval(int completedRestTicks, bool inCombat) =>
            inCombat
                ? HealthAndPowerInterval(true, true)
                : RestTickInterval(completedRestTicks);

        // Standing/combat timing. Resting uses RestTickInterval.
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
