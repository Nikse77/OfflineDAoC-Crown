namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-18 ("non abbandonare un bersaglio che sta per morire"): a bot whose current enemy is below
    /// <see cref="HealthBelowPercent"/> keeps it until it dies or gets away, instead of turning to the assist target, the
    /// kill order or a new attacker. A player's order, group protection and the pet on a healer still come first
    /// (BotBrain.AttackMostWanted). Pure.
    /// </summary>
    public static class BotDyingTarget
    {
        /// <summary>An enemy below this health percent is dying.</summary>
        public const int HealthBelowPercent = 25;

        /// <summary>A bot fighting at range keeps a dying enemy within this.</summary>
        public const int RangedReach = 1500;

        /// <summary>A melee bot keeps a dying enemy within its melee reach plus this (a short chase).</summary>
        public const int MeleeChaseMargin = 350;

        /// <summary>How far the dying enemy may be. Pure.</summary>
        public static int Reach(bool fightsAtRange, int meleeAttackRange) =>
            fightsAtRange ? RangedReach : meleeAttackRange + MeleeChaseMargin;

        /// <summary>Whether the bot keeps its current enemy. Pure.</summary>
        /// <param name="live">Alive, in the world and in the bot's region.</param>
        /// <param name="healthPercent">The enemy's health.</param>
        /// <param name="inReach">Within <see cref="Reach"/>.</param>
        /// <param name="stillFightable">Still in the bot's aggro list, attackable, not a player's pet and not mezzed or rooted.</param>
        public static bool Keeps(bool live, int healthPercent, bool inReach, bool stillFightable) =>
            live && healthPercent < HealthBelowPercent && inReach && stillFightable;
    }
}
