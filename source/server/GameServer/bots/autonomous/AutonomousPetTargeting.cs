using System;
using System.Collections.Generic;
using System.Linq;
using DOL.AI.Brain;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-10-28: in the battlegrounds the opposing bots changed target to hit the pets. A player (a real one or a
    /// bot) is always preferred over its pet; a pet is a target only when no player is there to take.
    /// Owner 2026-11-24: the same rule now covers every RvR bot, the frontiers included; PvE keeps its old targeting.
    /// </summary>
    public static class AutonomousPetTargeting
    {
        /// <summary>
        /// True for a bot that must prefer a player over its pet: an autonomous RvR bot in a frontier, or any autonomous
        /// bot in a battleground (the old rule, unchanged). A PvE bot in a frontier is not covered.
        /// </summary>
        public static bool AppliesTo(GameBot bot) =>
            bot?.IsAutonomousWorldBot == true &&
            (BattlegroundBrackets.IsBattlegroundRegion(bot.CurrentRegionID) ||
             (AutonomousObjectiveAssignments.Is(bot, eAutonomousObjectiveKind.RvR) &&
              AutonomousWorldBotController.IsBattleground(bot)));

        /// <summary>A pet controlled by a player or a bot (what the battleground scans call a pet).</summary>
        public static bool IsPlayerPet(GameLiving living) =>
            living is GameNPC { Brain: IControlledBrain brain } && IsTargetedAsPet(living is NecromancerPet, brain.GetLivingOwner() is IGamePlayer);

        /// <summary>
        /// Owner 2026-11-15: a necromancer's servant is the necromancer's body (its shade cannot be attacked while the servant lives), so
        /// the bots attack it like a bot of another realm: it is never held back for a player and never swapped for its owner. Pure.
        /// </summary>
        public static bool IsTargetedAsPet(bool necromancerServant, bool ownerIsPlayerLike) =>
            !necromancerServant && ownerIsPlayerLike;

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
