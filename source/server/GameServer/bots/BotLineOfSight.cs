namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-10-31: the bots shot spells through the walls of the keeps. A cast at a player was
    /// checked by that player's client; a cast at anything else had no check at all. The harmful-cast
    /// check now runs for every target, players included (owner 2026-12-02), through the shared
    /// <see cref="CombatLineOfSight"/>; the client remains the player's own line-of-sight check.
    /// </summary>
    public static class BotLineOfSight
    {
        /// <summary>Closer than this the target counts as in view whatever the ray says (a ray may graze the mesh edge).</summary>
        public const int AlwaysInViewDistance = CombatLineOfSight.AlwaysInViewDistance;
        public const long CacheMilliseconds = CombatLineOfSight.CacheMilliseconds;

        /// <summary>
        /// Whether a line of sight is worth checking: same zone and not touching. A player target is
        /// no longer excluded: the server does not rely on the client alone for a bot's harmful cast.
        /// </summary>
        public static bool ShouldCheck(bool targetIsPlayer, int distance, bool sameZone) =>
            sameZone && distance > AlwaysInViewDistance;

        /// <summary>True when a harmful cast from <paramref name="caster"/> at <paramref name="target"/> has no clear line.</summary>
        public static bool Blocks(GameLiving caster, GameObject target) => CombatLineOfSight.Blocks(caster, target);
    }
}
