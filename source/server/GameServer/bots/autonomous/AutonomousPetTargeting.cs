using System;
using System.Collections.Generic;
using System.Linq;
using DOL.AI.Brain;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-10-28: in the battlegrounds the opposing bots changed target to hit the pets. A player (a real one or a bot) is always
    /// preferred over its pet; a pet is a target only when no player is there to take.
    /// Owner 2026-11-24: the same rule covers every RvR bot, the frontiers included.
    /// Owner 2026-11-25: every pet with an owner is a player's or a bot's pet, so it is only met in PvP (a monster has no pet); the rule
    /// applies in every zone. All pets are ignored - a player or a bot is always chosen first, and a pet is attacked only when none is left -
    /// except the necromancer's servant, which is its owner's body and is targeted like a bot of another realm. A pet that attacks a healer of
    /// the group is controlled (mez, root, stun, or a melee stun style that leaves the pet at once) by a member that can, never attacked
    /// (rule 2, owner 2026-11-25).
    /// </summary>
    public static class AutonomousPetTargeting
    {
        /// <summary>
        /// A controlled pet that is not a bot and is not the necromancer's servant. Monsters have no pets (owner 2026-11-25), so an
        /// owned pet is always a player's or a bot's, met only in PvP. A gamebot itself is not a pet, even though BotBrain implements
        /// IControlledBrain: treating it as one made every enemy bot disappear from the target list whenever a player was in view.
        /// The servant is excluded: it is the necromancer's body and must be attacked.
        /// </summary>
        public static bool IsPlayerPet(GameLiving living) =>
            IsPet(living is GameNPC, living is GameNPC { Brain: IControlledBrain }, living is GameBot, living is NecromancerPet);

        /// <summary>Owner 2026-11-25: a real controlled pet, never a gamebot or the necromancer's servant.</summary>
        public static bool IsPet(bool isGameNpc, bool hasControlledBrain, bool isBot, bool isNecromancerServant) =>
            isGameNpc && hasControlledBrain && !isBot && !isNecromancerServant;

        /// <summary>A player or bot of a healing class (BotPartyRoles.IsHealingClass; the Paladin is not one).</summary>
        public static bool IsHealer(GameLiving living) => living switch
        {
            GamePlayer player => player.CharacterClass != null && BotPartyRoles.IsHealingClass((eCharacterClass)player.CharacterClass.ID),
            GameBot bot => bot.CharacterClass != null && BotPartyRoles.IsHealingClass((eCharacterClass)bot.CharacterClass.ID),
            _ => false,
        };

        /// <summary>Stunned, mesmerized or rooted: a control already holds the pet, so no second one is needed (or allowed to hit it).</summary>
        public static bool IsControlled(GameLiving pet)
        {
            if (pet == null)
                return false;
            if (pet.IsCrowdControlled)
                return true;
            return EffectListService.GetEffectOnTarget(pet, eEffect.MovementSpeedDebuff) is ECSGameSpellEffect root &&
                root.SpellHandler?.Spell is { Value: >= 99 };
        }

        /// <summary>Pure rule of rule 2: an ignorable pet, its victim a healer of the group, near enough to be controlled. </summary>
        public static bool HarassesHealer(bool petIsIgnorable, bool victimIsHealer, bool victimIsGroupMember, bool withinRadius) =>
            petIsIgnorable && victimIsHealer && victimIsGroupMember && withinRadius;

        /// <summary>A pet that is attacking a healer of the group within two thousand units of that healer. A controlled pet still counts:
        /// it must not be attacked (rule 1/2), only left alone until the control ends.</summary>
        public static bool HarassesGroupHealer(GameLiving pet, Group group)
        {
            if (group == null || !IsPlayerPet(pet))
                return false;
            if (pet.TargetObject is not GameLiving victim || victim.CurrentRegionID != pet.CurrentRegionID ||
                !group.GetMembersInTheGroup().Contains(victim))
                return false;
            return HarassesHealer(true, IsHealer(victim), true, pet.GetDistanceTo(victim) <= 2_000);
        }

        /// <summary>The nearest pet of the bot's group that is attacking one of its healers within two thousand units, or null. A pet already
        /// held by a control spell is not offered again.</summary>
        public static GameLiving PetHarassingHealer(GameBot bot)
        {
            Group group = bot?.Group;
            if (group == null)
                return null;
            foreach (GameNPC candidate in bot.GetNPCsInRadius(2_000))
                if (candidate.CurrentRegionID == bot.CurrentRegionID && !IsControlled(candidate) &&
                    HarassesGroupHealer(candidate, group))
                    return candidate;
            return null;
        }

        /// <summary>Rule 2: another living member of the group near enough to hold this pet, with a control spell or a melee stun style.</summary>
        public static bool AnotherMemberCanControl(GameBot bot, GameLiving pet)
        {
            Group group = bot?.Group;
            if (group == null || pet == null)
                return false;
            foreach (GameLiving member in group.GetMembersInTheGroup())
            {
                if (member == bot || !member.IsAlive || member is not GameBot other ||
                    CompanionEngagementMode.ForcedAssistTarget(other) != null)
                    continue;
                int distance = member.GetDistanceTo(pet);
                if ((other.CanCastCrowdControlSpells && distance <= 1_800) ||
                    (distance <= 1_500 && BotMeleeStylePolicy.HasUsableStunStyle(other, pet)))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Owner 2026-11-16: a bot that was hitting a necromancer's servant turns on the necromancer when the servant dies (the
        /// necromancer is then out of its shade and can be attacked). Only a living bot of another realm does. Pure.
        /// </summary>
        public static bool TurnsOnOwner(bool hunterIsBot, bool hunterAlive, eRealm hunterRealm, bool ownerAlive, eRealm ownerRealm) =>
            hunterIsBot && hunterAlive && ownerAlive && hunterRealm != ownerRealm && ownerRealm != eRealm.None;

        /// <summary>
        /// The bots that were attacking the servant and the aggro each held for it, taken before it dies (the death clears the
        /// attackers and the aggro).
        /// </summary>
        public static (GameBot Bot, long Aggro)[] HuntersOf(NecromancerPet servant) =>
            servant.attackComponent.AttackerTracker.Attackers.OfType<GameBot>()
                .Select(bot => (bot, (bot.Brain as BotBrain)?.GetBaseAggroAmount(servant) ?? 0)).ToArray();

        /// <summary>
        /// Each hunter takes the necromancer in the servant's place: it takes the aggro the servant had (at least 1) and the target
        /// at once, instead of waiting for its next scan of the area.
        /// </summary>
        public static void TurnOnOwner(GameLiving owner, IEnumerable<(GameBot Bot, long Aggro)> hunters)
        {
            foreach ((GameBot hunter, long aggro) in hunters)
            {
                if (!TurnsOnOwner(true, hunter.IsAlive, hunter.Realm, owner.IsAlive, owner.Realm) || hunter.Brain is not BotBrain brain)
                    continue;

                brain.AddToAggroList(owner, Math.Max(1, aggro));
                hunter.TargetObject = owner;
            }
        }

        /// <summary>The candidates without the pets, or all of them when only pets are left.</summary>
        public static IReadOnlyList<T> WithoutPetsWhenPlayersPresent<T>(IReadOnlyList<T> candidates, Func<T, bool> isPet)
        {
            if (candidates == null || candidates.Count == 0) return candidates;
            T[] players = candidates.Where(candidate => !isPet(candidate)).ToArray();
            return players.Length > 0 ? players : candidates;
        }
    }
}
