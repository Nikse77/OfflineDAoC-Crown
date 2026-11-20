namespace DOL.GS
{
    public static class BotRvrAmbush
    {
        public static bool IsStealthClass(eCharacterClass characterClass) => BotPoisonSupply.IsAssassin(characterClass) ||
            characterClass is eCharacterClass.Hunter or eCharacterClass.Scout or eCharacterClass.Ranger or eCharacterClass.Minstrel;

        public static bool IsEnemyCombatant(GameBot bot, GameLiving target) =>
            target is GamePlayer or GameBot && target.IsAlive && target.Realm != eRealm.None &&
            target.Realm != bot.Realm && target.CurrentRegionID == bot.CurrentRegionID;

        /// <summary>
        /// Owner 2026-11-20: a stealth class in a group plays as an attacker without stealth; it may use its stealth only when every member of
        /// the group can stealth too. Pure: one flag per member (a group of one, or none, is not a group).
        /// </summary>
        public static bool GroupMayStealth(System.Collections.Generic.IReadOnlyCollection<bool> memberCanStealth) =>
            memberCanStealth == null || memberCanStealth.Count <= 1 || System.Linq.Enumerable.All(memberCanStealth, canStealth => canStealth);

        /// <summary>Whether the group of this bot lets it stealth (<see cref="GroupMayStealth(System.Collections.Generic.IReadOnlyCollection{bool})"/>): a bot with no group may.</summary>
        public static bool GroupMayStealth(GameBot bot)
        {
            Group group = bot?.Group;
            if (group == null || group.MemberCount <= 1)
                return true;
            var flags = new System.Collections.Generic.List<bool>();
            foreach (GameLiving member in group.GetMembersInTheGroup())
                flags.Add(member switch
                {
                    GameBot other => other.CharacterClass != null && IsStealthClass((eCharacterClass)other.CharacterClass.ID) &&
                                     (other.GetSpecializationByName(Specs.Stealth)?.Level ?? 0) > 0,
                    GamePlayer player => (player.GetSpecializationByName(Specs.Stealth)?.Level ?? 0) > 0,
                    _ => false,
                });
            return GroupMayStealth(flags);
        }

        public static bool CanApproach(GameBot bot, GameLiving target) => bot != null &&
            GroupMayStealth(bot) &&
            IsStealthClass((eCharacterClass)bot.CharacterClass.ID) &&
            (bot.GetSpecializationByName(Specs.Stealth)?.Level ?? 0) > 0 &&
            bot.IsAlive && !bot.InCombat && !bot.IsAttacking && !bot.IsCasting && !bot.IsCrowdControlled &&
            !bot.IsOnHorse && bot.castingComponent?.HasPendingSkillRequests != true &&
            IsEnemyCombatant(bot, target) && bot.IsWithinRadius(target, 2_000) &&
            GameServer.ServerRules.IsAllowedToAttack(bot, target, true);
    }
}
