namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-18: a monster attacks a bot of its own accord only if the monster is not grey for the bot (the rule every monster
    /// already follows) and the bot is not grey for the monster. A level 31 monster no longer attacks a level 5 bot that walks past it.
    /// Only the autonomous bots below level 50 on a solo or group PvE task: not the players, not the companions, not the RvR, battleground,
    /// siege or raid bots, and not the realm's own NPCs (guards).
    /// </summary>
    public static class AutonomousPveAggroPolicy
    {
        /// <summary>The rule applies to bots below this level.</summary>
        public const int BelowLevel = 50;

        /// <summary>Pure rule: does the monster leave this bot alone?</summary>
        public static bool MonsterIgnoresBot(bool monsterHasNoRealm, int botLevel, eAutonomousObjectiveKind objective,
            bool botInRaid, ConColor botColorForMonster) =>
            monsterHasNoRealm && botLevel < BelowLevel && !botInRaid &&
            objective is eAutonomousObjectiveKind.SoloPve or eAutonomousObjectiveKind.GroupPve &&
            botColorForMonster <= ConColor.GREY;

        /// <summary>Called by the monster's brain before the aggro of a target is accepted (see <c>StandardMobBrain.CanAggroTarget</c>).</summary>
        public static bool MonsterIgnoresBot(GameNPC monster, GameLiving target)
        {
            // The cheap tests come first: this runs for every monster that scans for something to attack.
            if (monster == null || target is not GameBot { IsAutonomousWorldBot: true, IsTemporaryGroupHelper: false } bot ||
                bot.Level >= BelowLevel || monster.Realm != eRealm.None || !monster.IsObjectGreyCon(bot))
                return false;
            return MonsterIgnoresBot(true, bot.Level, AutonomousObjectiveAssignments.KindFor(bot),
                AutonomousRealmRaid.GetView(bot.Group) != null, ConColor.GREY);
        }

        /// <summary>
        /// Owner 2026-11-18: a monster's brain thinks only while a player, or a bot that it could attack, is near it (see
        /// <c>APlayerVicinityBrain</c>), so a monster pulled from a distance, or one that is not aggressive, did not react to the
        /// shot that hit it (70 of 80 failed ranged pulls in an hour, the monster out of combat). The pull wakes it.
        /// </summary>
        public static bool WakesPullTarget(eAutonomousObjectiveKind objective) =>
            objective is eAutonomousObjectiveKind.SoloPve or eAutonomousObjectiveKind.GroupPve;

        /// <summary>Wakes the brain of the monster an autonomous PvE bot is pulling (never an RvR, battleground or companion pull).</summary>
        public static void WakeForPull(GameBot bot, GameNPC target)
        {
            if (target == null || bot is not { IsAutonomousWorldBot: true, IsTemporaryGroupHelper: false } ||
                !WakesPullTarget(AutonomousObjectiveAssignments.KindFor(bot)))
                return;
            target.OnAutonomousBotNearby();
        }
    }
}
