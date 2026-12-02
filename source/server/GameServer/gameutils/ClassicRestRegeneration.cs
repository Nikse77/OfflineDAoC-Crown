using System;

namespace DOL.GS
{
    /// <summary>One timing/stance rule for real players and NPC-backed playerbots.
    /// Native property calculators still apply level, buffs, debuffs and server modifiers.</summary>
    public static class ClassicRestRegeneration
    {
        /// <summary>Owner 2026-12-02: sitting out of combat refills health in at
        /// most 30 seconds. With the 3-second sitting tick this is ten ticks of
        /// 10% maximum health, with the first tick sent as soon as the player sits.</summary>
        public const int SittingHealthRecoverySeconds = 30;
        public const int SittingHealthRecoveryTicks = 10;

        public static int HealthAndPowerInterval(bool sitting, bool inCombat)
        {
            return (6 - (sitting ? 3 : 0) + (inCombat ? 8 : 0) - (sitting && inCombat ? 1 : 0)) * 1000;
        }

        public static int SittingHealthPerTick(int nativeAmount, int maxHealth) =>
            Math.Max(nativeAmount, Math.Max(1, (int)Math.Ceiling(maxHealth * 0.10)));

        public static int BaseEndurancePerTick(bool sitting, bool inCombat, bool moving)
        {
            return inCombat || moving ? 0 : sitting ? 4 : 1;
        }
    }
}
