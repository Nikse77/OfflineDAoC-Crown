using DOL.AI.Brain;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-18: the RvR fight module, built like the epic boss module (bots/bossfight). It holds when a bot fights by the
    /// RvR rules and every threshold of those rules; <see cref="RvrFightTactics"/> holds the rules and BotBrain.RvrFight.cs the
    /// brain's side. The ordinary brain asks the module at a few fixed points (the tank's protection pick, its assist, Guard and
    /// Intercept); when the module has nothing to say the ordinary rules apply, and outside RvR nothing changes.
    /// </summary>
    public static class RvrFightMode
    {
        /// <summary>An enemy this close to a protected member is closing in on it.</summary>
        public const int ProtectApproachRadius = 500;
        /// <summary>An enemy hitting a protected member from farther away is peeled only within this distance of the tank.</summary>
        public const int ProtectRangedReach = 1000;
        /// <summary>The assist target must be within this distance of the tank.</summary>
        public const int AssistReach = 1500;
        /// <summary>At most one RVR_TANK_PROTECT line of each action (peel, guard, intercept) per tank in this time.</summary>
        public const long TankProtectLogIntervalMilliseconds = 10_000;

        /// <summary>
        /// A bot fights by the RvR rules: an autonomous gamebot, not led by a player, in the frontier, a battleground or a battle
        /// region. Player-led companions and PvE keep the ordinary rules.
        /// </summary>
        public static bool Applies(GameBot bot) =>
            bot is { IsAutonomousWorldBot: true, IsPlayerLedGroup: false } && AutonomousWorldBotController.IsBattleground(bot);
    }
}
