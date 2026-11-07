using DOL.Logging;

namespace DOL.GS
{
    /// <summary>Thresholds for putting a stuck bot pet back beside its owner.</summary>
    public static class BotPetStuckRecovery
    {
        internal static readonly Logger Log = LoggerManager.Create(typeof(BotPetStuckRecovery));

        // Only when the pet has fallen well behind; close pets settle normally.
        public const float MinimumDistance = 250f;
        // Less than this much movement counts as no progress.
        public const float MinimumProgress = 48f;
        public const long StuckMilliseconds = 10_000;

        /// <summary>
        /// A pet in combat, or whose owner is in combat, is not watched: it fights, and a stunned, mezzed or rooted pet
        /// (InCombat includes crowd control) cannot walk, so putting it beside its owner would free it (owner 2026-11-07).
        /// </summary>
        public static bool IsWatched(bool petInCombat, bool ownerInCombat) => !petInCombat && !ownerInCombat;

        public static bool IsStuck(long stuckSince, long now) => stuckSince > 0 && now - stuckSince >= StuckMilliseconds;
    }
}
