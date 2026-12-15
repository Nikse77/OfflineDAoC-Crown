using DOL.AI.Brain;

namespace DOL.GS
{
    public static class BotRvrAmbush
    {
        public static bool IsStealthClass(eCharacterClass characterClass) => BotPoisonSupply.IsAssassin(characterClass) ||
            characterClass is eCharacterClass.Hunter or eCharacterClass.Scout or eCharacterClass.Ranger or eCharacterClass.Minstrel;

        public static bool IsEnemyCombatant(GameBot bot, GameLiving target) =>
            target is GamePlayer or GameBot && target.IsAlive && target.Realm != eRealm.None &&
            target.Realm != bot.Realm && target.CurrentRegionID == bot.CurrentRegionID;

        /// <summary>Owner 2026-11-25: full range inside this arc (centred on the way the bot faces), half of it in the rest of the circle.</summary>
        public const float HiddenSightArcDegrees = 120f;

        /// <summary>Owner 2026-11-25: a bot never sees a hidden enemy farther than this, whatever its level and abilities.</summary>
        public const int HiddenSightMaximumRange = 1_900;

        /// <summary>
        /// Owner 2026-11-25: the native follow order considers itself arrived at one unit beyond its minimum distance
        /// (<see cref="NpcMovementComponent"/>), while the ambush approach counts the target as reached only inside the
        /// melee or bow range. Asking the follow for a point this much inside the range stops the bot where the approach then agrees it has
        /// arrived - otherwise it stood one unit out of reach, facing the target, hidden, and never attacked.
        /// </summary>
        public const int AmbushApproachInset = 25;

        /// <summary>The follow distance of an ambush approach that counts as arrived at <paramref name="range"/>. Pure.</summary>
        public static int AmbushFollowDistance(int range) => System.Math.Max(1, range - AmbushApproachInset);

        /// <summary>
        /// Owner 2026-11-25: nobody sees a hidden enemy in this arc behind (the last 25 degrees, centred on straight behind), at any distance:
        /// two stealths that stand back to back do not notice each other, whoever is looking.
        /// </summary>
        public const float HiddenBlindArcDegrees = 25f;

        /// <summary>Whether <paramref name="angleDegrees"/> (0 = straight ahead, as <see cref="GameObject.GetAngle"/>) is inside the arc ahead.</summary>
        public static bool InHiddenSightArc(float angleDegrees)
        {
            float half = HiddenSightArcDegrees / 2;
            return angleDegrees < half || angleDegrees >= 360 - half;
        }

        /// <summary>Whether <paramref name="angleDegrees"/> is in the blind arc behind (centred on 180 degrees).</summary>
        public static bool InHiddenBlindArc(float angleDegrees) =>
            System.Math.Abs(angleDegrees - 180f) <= HiddenBlindArcDegrees / 2f;

        /// <summary>
        /// The range at which a bot sees a hidden enemy, by the same rule a player has (GamePlayer.CanDetect, owner 2026-11-25): the level of
        /// the one looking minus the stealth specialization of the hidden one, times 20 plus 325; Detect Hidden against an enemy that has it
        /// not, is not camouflaged and is not vanished: 50 per level plus 650 (the level difference cannot go below zero). Owner 2026-12-15:
        /// the bases were 125 and 250; raised to 325 and 650 so that level 50 with composite 50 Stealth is detected at 325 units normally
        /// and 650 with Detect Hidden. The stealth buff of the one looking is added. Capped at
        /// <see cref="HiddenSightMaximumRange"/>.
        /// </summary>
        public static int HiddenSightRange(int viewerLevel, int targetStealthSpec, bool viewerDetectHidden, bool targetDetectHidden,
            bool targetCamouflage, bool targetVanished, int stealthBuffBonus = 0,
            bool viewerSeeHidden = false, bool targetIsAssassin = false)
        {
            if (targetVanished)
                return 0;
            int stealth = System.Math.Clamp(targetStealthSpec, 0, 50);
            int levelDifference = System.Math.Max(0, viewerLevel - stealth);
            int range = viewerDetectHidden && !targetDetectHidden && !targetCamouflage
                ? levelDifference * 50 + 650
                : levelDifference * 20 + 325;

            if (viewerSeeHidden && !targetIsAssassin && !targetCamouflage)
                range = System.Math.Max(range, 2700 - 36 * stealth);

            range += stealthBuffBonus;
            return System.Math.Min(range, HiddenSightMaximumRange);
        }

        /// <summary>
        /// Whether this bot sees that one, hidden: <see cref="HiddenSightRange"/> inside the arc ahead, half of it in the rest of the circle
        /// (owner 2026-11-25), and nothing at all in the <see cref="HiddenBlindArcDegrees"/> blind arc behind, at any distance, whoever is
        /// looking. Only the line of sight is left to the caller, which knows the map. A target that is not hidden is not this rule's
        /// business: true.
        /// </summary>
        public static bool SeesHidden(GameBot viewer, GameLiving target, float distance, float angleDegrees)
        {
            if (viewer == null || target == null || !target.IsStealthed)
                return true;
            int range = HiddenSightRange(viewer.Level, target.GetModifiedSpecLevel(Specs.Stealth),
                viewer.HasAbility(Abilities.DetectHidden), target.HasAbility(Abilities.DetectHidden),
                target.effectListComponent.ContainsEffectForEffectType(eEffect.Camouflage),
                target.effectListComponent.ContainsEffectForEffectType(eEffect.Vanish),
                viewer is IGamePlayer player ? player.BaseBuffBonusCategory[eProperty.Skill_Stealth] : 0,
                viewer.HasAbilityType(typeof(DOL.GS.RealmAbilities.AtlasOF_SeeHidden)),
                target is GamePlayer enemyPlayer ? enemyPlayer.CharacterClass.IsAssassin :
                    target is IGamePlayer enemyBot && enemyBot.CharacterClass?.IsAssassin == true);
            return SeesHidden(true, range, distance, angleDegrees);
        }

        /// <summary>The rule over its inputs: <paramref name="range"/> is <see cref="HiddenSightRange"/>. Pure.</summary>
        public static bool SeesHidden(bool targetHidden, int range, float distance, float angleDegrees)
        {
            if (!targetHidden)
                return true;
            if (InHiddenBlindArc(angleDegrees))
                return false;
            return distance <= (InHiddenSightArc(angleDegrees) ? range : range / 2f);
        }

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

        /// <summary>
        /// Owner 2026-12-03: an autonomous stealth class already hidden when it joins a mixed group must leave stealth.
        /// The group cannot hide as a whole, so the class plays as an ordinary attacker; staying hidden also caps its
        /// movement at stealth speed and makes the party wait for it.
        /// </summary>
        public static bool ShouldLeaveGroupStealth(bool autonomousWorldBot, bool stealthed, bool inGroup,
            bool groupMayStealth) =>
            autonomousWorldBot && stealthed && inGroup && !groupMayStealth;

        /// <summary>
        /// Owner 2026-11-26: the distance at which a bot that is not hidden yet starts the hidden approach (unchanged). A bot that is
        /// already hidden keeps its approach hidden beyond it, so it never leaves stealth on the way and enters it again.
        /// </summary>
        public const int HidingEntryRange = 2_000;

        /// <summary>
        /// The approach follows the target as far as the aggro list goes (<see cref="BotBrain.MAX_AGGRO_LIST_DISTANCE"/>), not only
        /// <see cref="HidingEntryRange"/>. Pure.
        /// </summary>
        public static bool WithinApproachDistance(double distance) => distance <= BotBrain.MAX_AGGRO_LIST_DISTANCE;

        /// <summary>
        /// Owner 2026-11-26: whether the approach stays hidden at this distance. A hidden bot keeps the approach hidden however far the
        /// target is (the bot used to leave stealth at the old 2,000-unit entry range and enter it again closer, which looked like a
        /// stealther dancing in and out of stealth). A bot that is not hidden yet keeps the entry range. Pure.
        /// </summary>
        public static bool HidesThroughApproach(bool alreadyHidden, double distance) =>
            alreadyHidden || distance <= HidingEntryRange;

        public static bool CanApproach(GameBot bot, GameLiving target) => bot != null &&
            GroupMayStealth(bot) &&
            IsStealthClass((eCharacterClass)bot.CharacterClass.ID) &&
            (bot.GetSpecializationByName(Specs.Stealth)?.Level ?? 0) > 0 &&
            bot.IsAlive && !bot.InCombat && !bot.IsAttacking && !bot.IsCasting && !bot.IsCrowdControlled &&
            !bot.IsOnHorse && bot.castingComponent?.HasPendingSkillRequests != true &&
            IsEnemyCombatant(bot, target) && WithinApproachDistance(bot.GetDistanceTo(target)) &&
            GameServer.ServerRules.IsAllowedToAttack(bot, target, true);
    }
}
