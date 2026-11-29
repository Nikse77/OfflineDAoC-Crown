namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-10-26: a /spawn healer (Cleric, Druid, Healer) holds its
    /// position while its group fights instead of walking back into formation
    /// between heals. It follows again when the fight is over, or at once if
    /// the leader moves beyond the leash. Autonomous gamebots are unchanged.
    /// </summary>
    public static class CompanionHealerCombatHold
    {
        public const int LeashRange = 1500;

        // The game counts a living in combat for ten seconds after its last
        // combat action, which kept healers planted long after the last kill.
        public const int CombatGraceMilliseconds = 3_000;

        public static bool Holds(bool temporaryCompanion, bool autonomous, bool support, bool groupInCombat,
            bool leaderWithinLeash) =>
            temporaryCompanion && !autonomous && support && groupInCombat && leaderWithinLeash;

        public static bool Holds(GameBot bot, GamePlayer leader) =>
            bot != null && leader != null &&
            Holds(bot.IsTemporaryGroupHelper, bot.IsAutonomousWorldBot, BotPartyRoles.IsSupport(bot),
                GroupInCombat(bot, leader),
                leader.CurrentRegion == bot.CurrentRegion && bot.IsWithinRadius(leader, LeashRange));

        private static bool GroupInCombat(GameBot bot, GamePlayer leader)
        {
            if (Fighting(leader) || Fighting(bot))
                return true;
            if (bot.Group == null)
                return false;
            foreach (GameLiving member in bot.Group.GetMembersInTheGroup())
            {
                if (member != null && member.IsAlive && Fighting(member))
                    return true;
            }
            return false;
        }

        /// <summary>For the log (COMPANION_FOLLOW_CHECK): who counts as fighting for the hold, by name; empty when nobody does.</summary>
        public static string FightingNames(GameBot bot, GamePlayer leader)
        {
            var names = new System.Collections.Generic.List<string>();
            if (leader != null && Fighting(leader)) names.Add($"{leader.Name}(leader)");
            if (bot != null && Fighting(bot)) names.Add($"{bot.Name}(self)");
            if (bot?.Group != null)
                foreach (GameLiving member in bot.Group.GetMembersInTheGroup())
                    if (member != null && member != leader && member != bot && member.IsAlive && Fighting(member))
                        names.Add($"{member.Name}({(member.IsAttacking ? "attacking" : "combat")})");
            return string.Join(",", names);
        }

        /// <summary>
        /// Owner 2026-11-29: entering combat mode without a target (drawing the sword) set
        /// IsAttacking and held the healer companions with no enemy around. Only an attack
        /// aimed at a living hostile target counts; a real combat action still counts
        /// through InCombatInLast, and a pet keeps its own check.
        /// </summary>
        public static bool CountsAsFighting(bool isAttacking, bool hasHostileTarget, bool inCombatInLast) =>
            inCombatInLast || isAttacking && hasHostileTarget;

        private static bool Fighting(GameLiving living) =>
            IsFighting(living) ||
            living.ControlledBrain?.Body is { IsAlive: true } pet && IsFighting(pet);

        private static bool IsFighting(GameLiving living) =>
            CountsAsFighting(living.IsAttacking, HasHostileTarget(living), living.InCombatInLast(CombatGraceMilliseconds));

        private static bool HasHostileTarget(GameLiving living) =>
            living.TargetObject is GameLiving target && target.IsAlive &&
            GameServer.ServerRules != null && GameServer.ServerRules.IsAllowedToAttack(living, target, true);
    }
}
