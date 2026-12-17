using System;
using System.Collections.Generic;
using System.Linq;
using DOL.GS;

namespace DOL.AI.Brain
{
    /// <summary>
    /// Owner 2026-12-17: in RvR (frontier, battlegrounds, battle regions) an autonomous tank protects first and assists second.
    /// It peels only for casters, healers and players, never for another melee member; an enemy in melee reach of such a
    /// member comes first, one closing within <see cref="RvrProtectApproachRadius"/> second, and one hitting it from range
    /// only when that enemy is within <see cref="RvrProtectRangedReach"/> of the tank. With nobody to protect, the tank takes
    /// the enemy most of its group's attackers are on (<see cref="RvrAssistReach"/>): an enemy player or bot first; a door,
    /// keep guard or monster only when no enemy player or bot is within that reach of the tank (owner: "se non ci sono nemici
    /// va bene che picchi le porte"). PvE and player-led companions keep the general rule of <see cref="FindProtectionTarget"/>.
    /// </summary>
    public partial class BotBrain
    {
        /// <summary>An enemy this close to a protected member is closing in on it.</summary>
        public const int RvrProtectApproachRadius = 500;
        /// <summary>An enemy hitting a protected member from farther away is peeled only within this distance of the tank.</summary>
        public const int RvrProtectRangedReach = 1000;
        /// <summary>The assist target must be within this distance of the tank.</summary>
        public const int RvrAssistReach = 1500;
        /// <summary>At most one RVR_TANK_PROTECT line per tank in this time.</summary>
        public const long RvrTankProtectLogIntervalMilliseconds = 10_000;

        /// <summary>No threat on a protected member.</summary>
        public const int RvrNoThreat = -1;

        private long _nextRvrTankProtectLogTick;

        /// <summary>The RvR rules apply to an autonomous tank, not led by a player, in an RvR area.</summary>
        private bool UsesRvrTankRules => IsTankClass && BotBody?.IsAutonomousWorldBot == true && !BotBody.IsPlayerLedGroup &&
            AutonomousWorldBotController.IsBattleground(Body);

        /// <summary>Whom an RvR tank protects: players, healers and casters. Pure.</summary>
        public static bool IsRvrProtectedVictim(bool victimIsPlayer, bool victimIsHealer, bool victimIsCaster) =>
            victimIsPlayer || victimIsHealer || victimIsCaster;

        /// <summary>
        /// How urgent an enemy on a protected member is: 0 in melee reach of it, 1 closing within
        /// <see cref="RvrProtectApproachRadius"/>, 2 farther but within <see cref="RvrProtectRangedReach"/> of the tank,
        /// otherwise <see cref="RvrNoThreat"/>. Pure.
        /// </summary>
        public static int RvrThreatRank(float enemyToVictim, int enemyMeleeReach, float enemyToTank)
        {
            if (enemyToVictim <= enemyMeleeReach) return 0;
            if (enemyToVictim <= RvrProtectApproachRadius) return 1;
            if (enemyToTank <= RvrProtectRangedReach) return 2;
            return RvrNoThreat;
        }

        /// <summary>Which targets of the attackers a tank may assist on.</summary>
        public enum RvrAssistPool { None, EnemyCharacters, Others }

        /// <summary>
        /// Enemy players and bots the attackers are on come first; their other targets (doors, keep guards, monsters) only when
        /// no enemy player or bot is near the tank. Pure.
        /// </summary>
        public static RvrAssistPool ChooseRvrAssistPool(bool attackersOnEnemyCharacter, bool attackersOnOther, bool enemyCharacterNear) =>
            attackersOnEnemyCharacter ? RvrAssistPool.EnemyCharacters :
            attackersOnOther && !enemyCharacterNear ? RvrAssistPool.Others :
            RvrAssistPool.None;

        /// <summary>The assist choice: the target with the most attackers on it, the nearest to the tank on a tie; -1 when there is none. Pure.</summary>
        public static int PickRvrAssistIndex(IReadOnlyList<(int Attackers, float DistanceToTank)> options)
        {
            int best = -1;
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Attackers <= 0) continue;
                if (best < 0 || options[i].Attackers > options[best].Attackers ||
                    options[i].Attackers == options[best].Attackers && options[i].DistanceToTank < options[best].DistanceToTank)
                    best = i;
            }
            return best;
        }

        private static bool IsRvrHealerMember(GameLiving member) =>
            PeelClass(member) is eCharacterClass characterClass && BotPartyRoles.IsHealingClass(characterClass);

        private static bool IsRvrCasterMember(GameLiving member) => member switch
        {
            GameBot { CharacterClass: not null } bot => PrefersSpellRange(bot.CharacterClass, grouped: true),
            GamePlayer { CharacterClass: not null } player => PrefersSpellRange(player.CharacterClass, grouped: true),
            _ => false,
        };

        private static bool IsRvrProtectedMember(GameLiving member) =>
            IsRvrProtectedVictim(member is GamePlayer, IsRvrHealerMember(member), IsRvrCasterMember(member));

        private GameLiving FindRvrProtectionTarget()
        {
            Group group = Body?.Group;
            if (group == null)
                return null;

            HashSet<GameLiving> protectedMembers = group.GetMembersInTheGroup()
                .Where(member => member != Body && member?.IsAlive == true && member.CurrentRegionID == Body.CurrentRegionID &&
                                 Body.IsWithinRadius(member, GROUP_DEFENSE_ASSIST_RADIUS) && IsRvrProtectedMember(member))
                .ToHashSet();
            if (protectedMembers.Count == 0)
                return null;

            GameLiving best = null;
            int bestRank = int.MaxValue, bestPriority = int.MaxValue;
            float bestDistance = float.MaxValue;
            foreach (GameLiving candidate in AggroList.Keys
                         .Concat(Body.GetNPCsInRadius(2600).Cast<GameLiving>())
                         .Concat(Body.GetPlayersInRadius(2600).Cast<GameLiving>())
                         .Distinct())
            {
                if (candidate?.IsAlive != true || AutonomousPetTargeting.IsPlayerPet(candidate) ||
                    candidate.TargetObject is not GameLiving victim || !protectedMembers.Contains(victim) ||
                    !CanAggroTarget(candidate))
                    continue;
                float toTank = Body.GetDistanceTo(candidate);
                int rank = RvrThreatRank(candidate.GetDistanceTo(victim), candidate.MeleeAttackRange + 50, toTank);
                if (rank == RvrNoThreat)
                    continue;
                int priority = ProtectionPriority(victim is GamePlayer, IsRvrHealerMember(victim), IsRvrCasterMember(victim));
                if (rank < bestRank || rank == bestRank && (priority < bestPriority || priority == bestPriority && toTank < bestDistance))
                {
                    best = candidate;
                    bestRank = rank;
                    bestPriority = priority;
                    bestDistance = toTank;
                }
            }

            if (best != null)
                LogRvrTankProtect("peel", best.TargetObject as GameLiving, best, $"rank={bestRank}");
            return best;
        }

        private GameLiving FindRvrAssistTarget()
        {
            Group group = Body?.Group;
            if (group == null)
                return null;

            var counts = new Dictionary<GameLiving, int>();
            foreach (GameLiving member in group.GetMembersInTheGroup())
            {
                if (member is not GameBot { CharacterClass: not null } attacker || attacker == Body || !attacker.IsAlive ||
                    BotPartyRoles.For((eCharacterClass)attacker.CharacterClass.ID) != BotPartyRole.Damage ||
                    !(attacker.IsAttacking || attacker.InCombat) ||
                    attacker.TargetObject is not GameLiving target || !target.IsAlive || target.Realm == Body.Realm)
                    continue;
                counts[target] = counts.GetValueOrDefault(target) + 1;
            }
            if (counts.Count == 0)
                return null;

            GameLiving[] reachable = counts.Keys
                .Where(target => target.CurrentRegionID == Body.CurrentRegionID && Body.IsWithinRadius(target, RvrAssistReach) &&
                                 !AutonomousPetTargeting.IsPlayerPet(target) && CanAggroTarget(target))
                .ToArray();
            GameLiving[] characters = reachable.Where(IsEnemyCharacter).ToArray();
            GameLiving[] others = reachable.Where(target => !IsEnemyCharacter(target)).ToArray();
            RvrAssistPool pool = ChooseRvrAssistPool(characters.Length > 0, others.Length > 0,
                others.Length > 0 && characters.Length == 0 && EnemyCharacterNear());
            GameLiving[] targets = pool switch
            {
                RvrAssistPool.EnemyCharacters => characters,
                RvrAssistPool.Others => others,
                _ => [],
            };
            int index = PickRvrAssistIndex(targets.Select(target => (counts[target], (float)Body.GetDistanceTo(target))).ToArray());
            return index < 0 ? null : targets[index];
        }

        private static bool IsEnemyCharacter(GameLiving living) => living is GamePlayer or GameBot;

        /// <summary>An enemy player or bot the tank could fight is within <see cref="RvrAssistReach"/>.</summary>
        private bool EnemyCharacterNear()
        {
            bool Enemy(GameLiving living) => living != Body && living.IsAlive && living.Realm != Body.Realm &&
                living.ObjectState == GameObject.eObjectState.Active && CanAggroTarget(living);
            foreach (GamePlayer player in Body.GetPlayersInRadius(RvrAssistReach))
                if (Enemy(player)) return true;
            foreach (GameNPC npc in Body.GetNPCsInRadius(RvrAssistReach))
                if (npc is GameBot bot && Enemy(bot)) return true;
            return false;
        }

        private void LogRvrTankProtect(string action, GameLiving victim, GameLiving enemy, string detail)
        {
            long now = GameLoop.GameLoopTime;
            if (now < _nextRvrTankProtectLogTick || !log.IsInfoEnabled)
                return;
            _nextRvrTankProtectLogTick = now + RvrTankProtectLogIntervalMilliseconds;
            log.Info($"RVR_TANK_PROTECT tank=\"{Body?.Name}\" id={BotBody?.DatabaseID} action={action} victim=\"{victim?.Name}\" " +
                     $"victimClass={PeelClass(victim)} enemy=\"{enemy?.Name}\" enemyDistance={(victim != null && enemy != null ? enemy.GetDistanceTo(victim) : -1)} " +
                     $"region={Body?.CurrentRegionID} {detail}");
        }
    }
}
