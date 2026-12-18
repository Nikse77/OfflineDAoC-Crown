using System.Collections.Generic;
using System.Linq;
using DOL.GS;

namespace DOL.AI.Brain
{
    /// <summary>
    /// Owner 2026-12-17/18: the brain's side of the RvR fight module (<see cref="RvrFightMode"/>, <see cref="RvrFightTactics"/>).
    /// The ordinary brain calls it from FindProtectionTarget (the tank's protection pick), AttackMostWanted (the tank's assist)
    /// and MaintainTankPeel (Guard and Intercept).
    /// </summary>
    public partial class BotBrain
    {
        private long _nextRvrPeelLogTick, _nextRvrGuardLogTick, _nextRvrInterceptLogTick;

        /// <summary>The RvR tank rules apply: a tank fighting by the RvR rules.</summary>
        private bool UsesRvrTankRules => IsTankClass && RvrFightMode.Applies(BotBody);

        private static bool IsRvrHealerMember(GameLiving member) =>
            PeelClass(member) is eCharacterClass characterClass && BotPartyRoles.IsHealingClass(characterClass);

        private static bool IsRvrCasterMember(GameLiving member) => member switch
        {
            GameBot { CharacterClass: not null } bot => PrefersSpellRange(bot.CharacterClass, grouped: true),
            GamePlayer { CharacterClass: not null } player => PrefersSpellRange(player.CharacterClass, grouped: true),
            _ => false,
        };

        private static bool IsRvrProtectedMember(GameLiving member) =>
            RvrFightTactics.IsProtectedVictim(member is GamePlayer, IsRvrHealerMember(member), IsRvrCasterMember(member));

        /// <summary>The tank's protection pick in RvR (FindProtectionTarget asks it first).</summary>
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
                int rank = RvrFightTactics.ThreatRank(candidate.GetDistanceTo(victim), candidate.MeleeAttackRange + 50, toTank);
                if (rank == RvrFightTactics.NoThreat)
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
                LogRvrTankProtect("peel", ref _nextRvrPeelLogTick, best.TargetObject as GameLiving, best, $"rank={bestRank}");
            return best;
        }

        /// <summary>The tank's assist in RvR when nobody needs protecting (AttackMostWanted asks it).</summary>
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
                .Where(target => target.CurrentRegionID == Body.CurrentRegionID && Body.IsWithinRadius(target, RvrFightMode.AssistReach) &&
                                 !AutonomousPetTargeting.IsPlayerPet(target) && CanAggroTarget(target))
                .ToArray();
            GameLiving[] characters = reachable.Where(IsEnemyCharacter).ToArray();
            GameLiving[] others = reachable.Where(target => !IsEnemyCharacter(target)).ToArray();
            RvrFightTactics.AssistPool pool = RvrFightTactics.ChooseAssistPool(characters.Length > 0, others.Length > 0,
                others.Length > 0 && characters.Length == 0 && EnemyCharacterNear());
            GameLiving[] targets = pool switch
            {
                RvrFightTactics.AssistPool.EnemyCharacters => characters,
                RvrFightTactics.AssistPool.Others => others,
                _ => [],
            };
            int index = RvrFightTactics.PickAssistIndex(targets.Select(target => (counts[target], (float)Body.GetDistanceTo(target))).ToArray());
            return index < 0 ? null : targets[index];
        }

        private static bool IsEnemyCharacter(GameLiving living) => living is GamePlayer or GameBot;

        /// <summary>An enemy player or bot the tank could fight is within <see cref="RvrFightMode.AssistReach"/>.</summary>
        private bool EnemyCharacterNear()
        {
            bool Enemy(GameLiving living) => living != Body && living.IsAlive && living.Realm != Body.Realm &&
                living.ObjectState == GameObject.eObjectState.Active && CanAggroTarget(living);
            foreach (GamePlayer player in Body.GetPlayersInRadius(RvrFightMode.AssistReach))
                if (Enemy(player)) return true;
            foreach (GameNPC npc in Body.GetNPCsInRadius(RvrFightMode.AssistReach))
                if (npc is GameBot bot && Enemy(bot)) return true;
            return false;
        }

        /// <summary>RvR, for Guard and Intercept: an enemy player, bot or monster in melee reach is attacking this member.</summary>
        private static bool BeingHitInMeleeRvr(GameLiving member)
        {
            bool Hits(GameLiving enemy) => enemy.IsAlive && enemy.Realm != member.Realm && enemy.TargetObject == member &&
                (enemy.IsAttacking || enemy.InCombat) && enemy.IsWithinRadius(member, enemy.MeleeAttackRange + 50);
            foreach (GamePlayer player in member.GetPlayersInRadius(400))
                if (Hits(player)) return true;
            foreach (GameNPC npc in member.GetNPCsInRadius(400))
                if (!AutonomousPetTargeting.IsPlayerPet(npc) && Hits(npc)) return true;
            return false;
        }

        /// <summary>RVR_TANK_PROTECT: each action (peel, guard, intercept) has its own clock, so the frequent peel never hides the others.</summary>
        private void LogRvrTankProtect(string action, ref long nextTick, GameLiving victim, GameLiving enemy, string detail)
        {
            long now = GameLoop.GameLoopTime;
            if (now < nextTick || !log.IsInfoEnabled)
                return;
            nextTick = now + RvrFightMode.TankProtectLogIntervalMilliseconds;
            log.Info($"RVR_TANK_PROTECT tank=\"{Body?.Name}\" id={BotBody?.DatabaseID} action={action} victim=\"{victim?.Name}\" " +
                     $"victimClass={PeelClass(victim)} enemy=\"{enemy?.Name}\" enemyDistance={(victim != null && enemy != null ? enemy.GetDistanceTo(victim) : -1)} " +
                     $"region={Body?.CurrentRegionID} {detail}");
        }
    }
}
