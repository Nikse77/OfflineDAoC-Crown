using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.Effects;
using DOL.GS.PacketHandler;
using DOL.GS.RealmAbilities;
using DOL.GS.SkillHandler;
using DOL.GS.Spells;
using DOL.GS.Styles;
using DOL.Logging;

namespace DOL.AI.Brain
{
    public partial class BotBrain : ABrain, IOldAggressiveBrain, IControlledBrain
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        public GameBot BotBody => Body as GameBot;
        private long _nextPoisonSupplyTick;

        #region IControlledBrain Implementation

        public GameLiving Owner => BotBody?.Owner;

        public eWalkState WalkState { get; protected set; } = eWalkState.Follow;

        public eAggressionState AggressionState { get; set; } = eAggressionState.Defensive;

        public bool IsMainPet { get; set; } = true;

        public virtual void Attack(GameObject target)
        {
            if (AggressionState == eAggressionState.Passive)
                AggressionState = eAggressionState.Defensive;

            if (target is GameLiving livingTarget && livingTarget != Body.TargetObject)
            {
                AddToAggroList(livingTarget, 1);
                FSM.SetCurrentState(eFSMStateType.AGGRO);
                // An attack/pull order changes the next decision target. It
                // must not cancel a legal cast already in flight; repeated
                // assist or pet-related orders otherwise make list casters
                // interrupt themselves forever.
                AttackMostWanted();
            }
        }

        public virtual void Disengage()
        {
            _orderedPullTarget = null;
            _returnToFormationAfterPull = false;
            ClearAggroList();
            FSM.SetCurrentState(eFSMStateType.FOLLOW);
        }

        public virtual void CheckAggressionStateOnPlayerOrder()
        {
            // Bots use their own AI logic, aggression state is managed by FSM
        }

        public virtual void Follow(GameObject target)
        {
            WalkState = eWalkState.Follow;
            if (target != null)
                Body.Follow(target, BotManager.FOLLOW_DISTANCE, BotManager.MAX_FOLLOW_DISTANCE);
        }

        public virtual void FollowOwner()
        {
            Follow(BotBody?.Owner);
        }

        public virtual void Stay()
        {
            WalkState = eWalkState.Stay;
            Body.StopMoving();
            FSM.SetCurrentState(eFSMStateType.IDLE);
        }

        public virtual void ComeHere()
        {
            if (BotBody?.Owner != null)
            {
                WalkState = eWalkState.ComeHere;
                Body.StopFollowing();
                Body.PathTo(BotBody.Owner, Body.MaxSpeed);
            }
        }

        public virtual void Goto(GameObject target)
        {
            if (target != null)
            {
                WalkState = eWalkState.GoTarget;
                Body.StopFollowing();
                Body.PathTo(target, Body.MaxSpeed);
            }
        }

        public virtual void UpdatePetWindow()
        {
            // Bots don't use pet windows - this is for player-controlled pets
        }

        public virtual GamePlayer GetPlayerOwner()
        {
            return BotBody?.Owner;
        }

        public virtual GameNPC GetNPCOwner()
        {
            return null; // Bots are always owned by players
        }

        public virtual GameLiving GetLivingOwner()
        {
            return BotBody?.Owner;
        }

        public virtual void SetAggressionState(eAggressionState state)
        {
            AggressionState = state;
        }

        #endregion

        #region IOldAggressiveBrain

        public int AggroLevel { get; set; } = 100;
        public int AggroRange { get; set; } = 3600;

        #endregion

        #region Aggro List

        private GameLiving _recentDirectAttacker;
        private long _recentDirectAttackTick;

        public const int MAX_AGGRO_DISTANCE = 3600;
        public const int MAX_AGGRO_LIST_DISTANCE = 6000;
        private const int EFFECTIVE_AGGRO_AMOUNT_CALCULATION_DISTANCE_THRESHOLD = 500;

        protected ConcurrentDictionary<GameLiving, AggroAmount> AggroList { get; private set; } = new();
        protected List<(GameLiving, long)> OrderedAggroList { get; private set; } = [];
        public GameLiving LastHighestThreatInAttackRange { get; private set; }

        public class AggroAmount(long @base = 0)
        {
            public long Base { get; set; } = @base;
            public long Effective { get; set; }
        }

        /// <summary>Owner 2026-12-02: a pet's optional fight does not make the bot itself
        /// "has aggro"; the necromancer's servant is the exception.</summary>
        public virtual bool HasAggro =>
            BotPetState.NecromancerServantIsFighting(BotBody) ||
            !AggroList.IsEmpty && !BotPetState.IsPetOnlyFight(BotBody);

        private GameLiving _committedDungeonPull;
        private long _committedDungeonPullUntil;

        /// <summary>
        /// Owner 2026-11-18: a pull is committed in a dungeon (as it always was) and now also in the open world for an autonomous bot on
        /// a PvE task: the six-second idle timeout of the aggro state sent a bot that pulled a monster more than about a thousand units
        /// away back to IDLE (target and aggro list cleared) before it got there, which is what 144 of 147 pull timeouts of an hour showed.
        /// RvR, battleground and raid bots are not covered outdoors.
        /// </summary>
        public static bool CanCommitPull(bool autonomousWorldBot, bool playerLed, bool inDungeon, eAutonomousObjectiveKind objective,
            bool targetAlive) =>
            autonomousWorldBot && !playerLed && targetAlive && (inDungeon || AutonomousPveAggroPolicy.WakesPullTarget(objective));

        public void CommitDungeonPull(GameLiving target)
        {
            if (!CanCommitPull(BotBody?.IsAutonomousWorldBot == true, BotBody?.IsPlayerLedGroup == true,
                    Body.CurrentZone?.IsDungeon == true, AutonomousObjectiveAssignments.KindFor(BotBody), target?.IsAlive == true))
                return;
            // Native combat's six-second idle timeout is shorter than travel
            // plus a first cast. Give a deliberately selected corridor pull a
            // bounded approach window; ordinary aggro and watchdogs still own
            // real combat, deaths and genuinely unreachable targets.
            _committedDungeonPull = target;
            _committedDungeonPullUntil = GameLoop.GameLoopTime + 30_000;
        }

        public static bool RetainCommittedDungeonPull(bool alive, bool sameRegion, bool inAggro,
            long now, long until) => alive && sameRegion && inAggro && now < until;

        private bool HasCommittedDungeonPull => _committedDungeonPull != null &&
            RetainCommittedDungeonPull(_committedDungeonPull.IsAlive,
                _committedDungeonPull.CurrentRegion == Body.CurrentRegion,
                AggroList.ContainsKey(_committedDungeonPull), GameLoop.GameLoopTime, _committedDungeonPullUntil);

        public virtual void AddToAggroList(GameLiving living, long aggroAmount)
        {
            if (Body.IsConfused || !Body.IsAlive || living == null)
                return;

            if (BotBody?.DuelPartner is GameLiving duelPartner && living != duelPartner)
                return;

            ForceAddToAggroList(living, aggroAmount);
        }

        // A player cannot target an NPC flagged CANTTARGET, so a bot does not fight one either. Run 27 (2026-10-19): Galladoria's
        // Corrupt Primal of Fire leaves short-lived "trail of fire" patches (untargetable, 99% resists, gone in 6 s) that burn
        // whoever stands in them; 145 raiders by the Magical Earthmender were swinging at them and 2 at the Earthmender.
        public static bool IsUntargetable(GameLiving living) => living is GameNPC { Flags: var flags } && (flags & GameNPC.eFlags.CANTTARGET) != 0;

        /// <summary>
        /// Owner 2026-12-19 ("non devono prendere target inutili"): a monster no bot gains anything by fighting is neither
        /// picked nor kept: one marked <see cref="IUselessBotTarget"/> (Sys'sro's Pit Monsters, immune to all but Essence),
        /// and one immune to all damage right now (<see cref="Abilities.DamageImmunity"/>: Dra'argus while his sphere lives,
        /// Blight while growing, the Parthanan farm bosses during a sacrifice, Evern returning home), only until that ends.
        /// </summary>
        public static bool IsUselessTarget(GameLiving living) =>
            living is IUselessBotTarget || living?.HasAbility(Abilities.DamageImmunity) == true;

        public void ForceAddToAggroList(GameLiving living, long aggroAmount)
        {
            if (IsUntargetable(living) || IsUselessTarget(living)) return;
            if (BotBody?.DuelPartner is GameLiving duelPartner && living != duelPartner) return;
            if (CompanionKeepChase.DropsTarget(BotBody, living)) return;
            if (!CompanionBattlegroundMelee.Allows(BotBody, living)) return;
            if (!CompanionEngagementMode.Allows(Body, living)) return;
            if (_autonomousWorldController?.IgnoresTarget(living) == true) return;
            if (CompanionRaidSiege.Ignores(Body as GameBot, living)) return;
            if (aggroAmount > 0)
            {
                foreach (ProtectECSGameEffect protect in living.effectListComponent.GetAbilityEffects().Where(e => e.EffectType is eEffect.Protect))
                {
                    if (protect.Target != living)
                        continue;

                    GameLiving protectSource = protect.Source;

                    if (protectSource.IsIncapacitated || protectSource.IsSitting)
                        continue;

                    if (!living.IsWithinRadius(protectSource, ProtectAbilityHandler.PROTECT_DISTANCE))
                        continue;

                    int abilityLevel = protectSource.GetAbilityLevel(Abilities.Protect);
                    long protectAmount = (long)(abilityLevel * 0.1 * aggroAmount);

                    if (protectAmount > 0)
                    {
                        aggroAmount -= protectAmount;

                        if (protectSource is GamePlayer playerProtectSource)
                        {
                            playerProtectSource.Out.SendMessage(
                                $"You absorb {protectAmount} aggro from {living.GetName(0, false)} for {Body.GetName(0, false)}!",
                                eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }

                        AggroList.AddOrUpdate(protectSource, Add, Update, protectAmount);
                    }
                }
            }

            AggroList.AddOrUpdate(living, Add, Update, aggroAmount);

            if (living is IGamePlayer player)
            {
                if (player.Group != null)
                {
                    foreach (GamePlayer playerInGroup in player.Group.GetPlayersInTheGroup())
                    {
                        if (playerInGroup != living)
                            AggroList.TryAdd((GameLiving)playerInGroup, new());
                    }
                }
            }

            static AggroAmount Add(GameLiving key, long arg)
            {
                return new(Math.Max(0, arg));
            }

            static AggroAmount Update(GameLiving key, AggroAmount oldValue, long arg)
            {
                oldValue.Base = Math.Max(0, oldValue.Base + arg);
                return oldValue;
            }
        }

        public virtual void RemoveFromAggroList(GameLiving living)
        {
            AggroList.TryRemove(living, out _);
        }

        public long GetBaseAggroAmount(GameLiving living)
        {
            return AggroList.TryGetValue(living, out AggroAmount aggroAmount) ? aggroAmount.Base : 0;
        }

        private long _nextStaleTargetLog;

        /// <summary>
        /// Owner 2026-12-15: in the dragon raid of 23:50 four groups stood at the lair marker until the dragon's breath hit
        /// them. Their bots had entered the aggro state on the march (group help against the giants); the aggro list then
        /// emptied outside the state machine (stale target drop), and the autonomous controller kept every turn while there
        /// was no fight, so the aggro state's own think, the only way out of it, never ran. Every later
        /// <c>SetCurrentState(AGGRO)</c> ran the aggro exit first and cleared the target it had just set (the raid engage of
        /// the dragon). An autonomous bot not led by a player now applies that same exit before its turn: the aggro list is
        /// cleaned with the state's own rule and, when nothing is left, the bot goes back to follow or idle.
        /// </summary>
        private void LeaveFinishedAggroState()
        {
            if (BotBody is not { IsAutonomousWorldBot: true, IsPlayerLedGroup: false } bot ||
                FSM.GetCurrentState()?.StateType != eFSMStateType.AGGRO)
                return;
            foreach (GameLiving living in AggroList.Keys)
            {
                if (ShouldBeRemovedFromAggroList(living))
                    AggroList.TryRemove(living, out _);
            }
            if (!AutonomousGroupCombat.LeavesFinishedAggroState(true, AggroList.IsEmpty, HasAggro,
                    ActiveOrderedPullTarget != null, bot.IsMezzed || bot.IsStunned))
                return;
            FSM.SetCurrentState(AssistedPlayer?.IsAlive == true ? eFSMStateType.FOLLOW : eFSMStateType.IDLE);
        }

        /// <summary>
        /// Owner 2026-12-14: an autonomous bot lets go of an enemy target it no longer faces (dead, another region, beyond
        /// <see cref="MAX_AGGRO_LIST_DISTANCE"/>). The aggro cleanup removed such an enemy from the list but left it as
        /// TargetObject, and the group help copied it again from there. Companions of players keep their own rules.
        /// </summary>
        private void DropStaleEnemyTarget()
        {
            if (BotBody is not { IsAutonomousWorldBot: true } bot || bot.TargetObject is not GameLiving target || target == bot ||
                target.Realm == bot.Realm)
                return;
            bool sameRegion = target.CurrentRegionID == bot.CurrentRegionID;
            double distance = sameRegion ? bot.GetDistanceTo(target) : double.MaxValue;
            if (!AutonomousGroupCombat.IsStaleEnemyTarget(target.IsAlive, sameRegion, distance))
                return;
            RemoveFromAggroList(target);
            if (bot.IsAttacking)
                bot.StopAttack();
            bot.TargetObject = null;
            // Owner 2026-12-15: a dead target is an ordinary kill (99.7% of 65,000 lines in 2.5 hours); only a live enemy left
            // far away or in another region is logged.
            if (target.IsAlive && GameLoop.GameLoopTime >= _nextStaleTargetLog && log.IsInfoEnabled)
            {
                _nextStaleTargetLog = GameLoop.GameLoopTime + 60_000;
                log.Info($"BOT_STALE_TARGET_DROPPED bot=\"{bot.Name}\" id={bot.DatabaseID} target=\"{target.Name}\" alive={target.IsAlive} " +
                         $"targetRegion={target.CurrentRegionID} region={bot.CurrentRegionID} " +
                         $"distance={(sameRegion ? ((int)distance).ToString() : "other-region")}");
            }
        }

        public virtual void ClearAggroList()
        {
            _committedDungeonPull = null;
            _committedDungeonPullUntil = 0;
            AggroList.Clear();

            lock (((ICollection)OrderedAggroList).SyncRoot)
            {
                OrderedAggroList.Clear();
            }

            LastHighestThreatInAttackRange = null;
        }

        protected virtual bool ShouldBeRemovedFromAggroList(GameLiving living)
        {
            return !living.IsAlive ||
                   IsUntargetable(living) ||
                   living.ObjectState != GameObject.eObjectState.Active ||
                   living.CurrentRegion != Body.CurrentRegion ||
                   !Body.IsWithinRadius(living, MAX_AGGRO_LIST_DISTANCE) ||
                   IsUselessTarget(living) ||
                   CompanionKeepChase.DropsTarget(BotBody, living) ||
                   !CompanionBattlegroundMelee.Allows(BotBody, living) ||
                   (!GameServer.ServerRules.IsAllowedToAttack(Body, living, true) && !living.effectListComponent.ContainsEffectForEffectType(eEffect.Shade));
        }

        protected virtual bool ShouldBeIgnoredFromAggroList(GameLiving living)
        {
            return living.effectListComponent.ContainsEffectForEffectType(eEffect.Shade);
        }

        protected virtual GameLiving CleanUpAggroListAndGetHighestModifiedThreat() =>
            CollectAggroCandidates(null);

        /// <summary>Owner 2026-12-10: one cleanup shared by the normal aggro pick and the companion
        /// kill-order. <paramref name="candidates"/> is null on the normal path and a reusable list for a
        /// companion; it receives the targets that passed every filter.</summary>
        private GameLiving CollectAggroCandidates(List<GameLiving> candidates)
        {
            candidates?.Clear();
            OrderedAggroList.Clear();

            int attackRange = Body.attackComponent.AttackRange;
            GameLiving highestThreat = null;
            KeyValuePair<GameLiving, AggroAmount> currentTarget = default;
            long highestEffectiveAggro = -1;
            long highestEffectiveAggroInAttackRange = -1;

            // A mesmerized or rooted monster waits while anything else is in the fight (BotBrain.CrowdControlRespect).
            bool uncontrolledAvailable = false;
            // The monster the player is mesmerizing, stunning or rooting is left alone even before the spell lands.
            GameLiving leaderHeld = PlayerLedPullCoordinator.LeaderControlTarget(AssistedPlayer);
            foreach (GameLiving candidate in AggroList.Keys)
            {
                if (candidate is { IsAlive: true } && !ShouldBeIgnoredFromAggroList(candidate) && !IsBreakablyControlled(candidate))
                {
                    uncontrolledAvailable = true;
                    break;
                }
            }

            foreach (var pair in AggroList)
            {
                GameLiving living = pair.Key;

                if (ShouldBeRemovedFromAggroList(living))
                {
                    AggroList.TryRemove(living, out _);
                    continue;
                }

                if (ShouldBeIgnoredFromAggroList(living))
                    continue;

                if (PassOverControlled(IsBreakablyControlled(living), uncontrolledAvailable) ||
                    living == leaderHeld)
                    continue;

                if (Body.TargetObject == living)
                    currentTarget = pair;
                candidates?.Add(living);

                AggroAmount aggroAmount = pair.Value;
                double distance = Body.GetDistanceTo(living);
                aggroAmount.Effective = distance > EFFECTIVE_AGGRO_AMOUNT_CALCULATION_DISTANCE_THRESHOLD ?
                                        (long)Math.Ceiling(aggroAmount.Base * (EFFECTIVE_AGGRO_AMOUNT_CALCULATION_DISTANCE_THRESHOLD / distance)) :
                                        aggroAmount.Base;

                if (aggroAmount.Effective > highestEffectiveAggroInAttackRange)
                {
                    if (distance <= attackRange)
                    {
                        highestEffectiveAggroInAttackRange = aggroAmount.Effective;
                        LastHighestThreatInAttackRange = living;
                    }

                    if (aggroAmount.Effective > highestEffectiveAggro)
                    {
                        highestEffectiveAggro = aggroAmount.Effective;
                        highestThreat = living;
                    }
                }
            }

            if (highestThreat != null)
            {
                if (currentTarget.Key != null && currentTarget.Key != highestThreat && currentTarget.Value.Effective >= highestEffectiveAggro)
                    highestThreat = currentTarget.Key;
            }
            else
            {
                return AggroList.FirstOrDefault().Key?.ControlledBrain?.Body;
            }

            return highestThreat;
        }

        protected virtual GameLiving CalculateNextAttackTarget()
        {
            return CleanUpAggroListAndGetHighestModifiedThreat();
        }

        /// <summary>Owner 2026-12-10: companions without a player order choose their default target by the RvR
        /// kill-order heuristic, among the enemies already in their aggro list. Explicit orders and the other
        /// forced targets still win in the combat decision.</summary>
        private GameLiving CalculateCompanionTarget()
        {
            if (!RvrTargetPriority.CompanionUsesKillOrder(RvrTargetPriority.RVR_TARGET_PRIORITY_ENABLED,
                    BotBody?.IsPlayerLedGroup == true, BotBody?.CurrentZone?.IsRvR == true))
                return CalculateNextAttackTarget();

            GameLiving highest = CollectAggroCandidates(_companionCandidates);
            for (int i = _companionCandidates.Count - 1; i >= 0; i--)
                if (!RvrTargetPriority.IsEnemyRealmTarget(BotBody.Realm, _companionCandidates[i].Realm))
                    _companionCandidates.RemoveAt(i);
            if (_companionCandidates.Count == 0)
                return highest;

            int warbandSize = Body.Group?.GetMembersInTheGroup().OfType<GameBot>().Count() ?? 1;
            int window = Math.Min(_companionCandidates.Count, Math.Max(2, warbandSize));
            _companionCandidates.Sort((left, right) => Body.GetDistanceTo(left).CompareTo(Body.GetDistanceTo(right)));
            if (_companionCandidates.Count > window)
                _companionCandidates.RemoveRange(window, _companionCandidates.Count - window);
            return RvrTargetPriority.PickTarget(BotBody, _companionCandidates) ?? highest;
        }

        public virtual bool CanAggroTarget(GameLiving target)
        {
            if (!CompanionEngagementMode.Allows(Body, target)) return false;
            if (!GameServer.ServerRules.IsAllowedToAttack(Body, target, true))
                return false;

            GameLiving realTarget = target;

            if (realTarget is GameNPC npcTarget
                && npcTarget.Brain is IControlledBrain npcTargetBrain
                && npcTargetBrain.GetLivingOwner() is GameLiving livingOwner)
            {
                realTarget = livingOwner;
            }

            if (realTarget is IGamePlayer && realTarget.Realm != Body.Realm)
                return true;

            // An enemy keep's doors and walls are fought whatever their con (owner 2026-10-29: companions would not help
            // the player break a battleground keep's door).
            if (realTarget is DOL.GS.Keeps.GameKeepDoor or DOL.GS.Keeps.GameKeepComponent && realTarget.Realm != Body.Realm)
                return true;

            // Evaluate the monster from the character's perspective, not the
            // reverse. The native NPC check rejected purple pulls because the
            // character was grey to the monster. Camp selection owns difficulty;
            // this shared execution gate only excludes non-XP grey monsters.
            if (Body.IsObjectGreyCon(realTarget))
                return false;

            return AggroLevel > 0;
        }

        /// <summary>
        /// Retaliation is not a new XP pull. A grey creature that actually hit
        /// the bot (or is already fighting its pet) must still be defendable.
        /// Keep proactive camp/pull selection on CanAggroTarget, while this
        /// narrower gate checks only live attack legality.
        /// </summary>
        private bool CanDefendAgainst(GameLiving target) =>
            target?.IsAlive == true &&
            CompanionEngagementMode.Allows(Body, target) &&
            target.ObjectState == GameObject.eObjectState.Active &&
            target.CurrentRegion == Body.CurrentRegion &&
            GameServer.ServerRules.IsAllowedToAttack(Body, target, true);

        public virtual void OnAttackedByEnemy(AttackData ad)
        {
            CompanionPvpEngagement.RecordThreat(BotBody, Body, ad);
            if (!Body.IsAlive || Body.ObjectState != GameObject.eObjectState.Active || FSM.GetCurrentState() == FSM.GetState(eFSMStateType.PASSIVE))
                return;

            if (ad.GeneratesAggro)
            {
                if (BotBody?.IsRecoveryResting == true)
                    BotBody.WakeRecoveryRest();
                ConvertDamageToAggroAmount(ad.Attacker, Math.Max(1, ad.Damage + ad.CriticalDamage));
                if (ad.Attacker?.IsAlive == true && ad.Attacker != Body)
                {
                    _recentDirectAttacker = ad.Attacker;
                    _recentDirectAttackTick = GameLoop.GameLoopTime;
                }
                // A remote efficient bot may otherwise spend its one immediate
                // wake-up merely changing IDLE/FOLLOW to AGGRO, then wait for a
                // second background planning interval before retaliating. Enter
                // combat here, exactly as StandardMobBrain does when aggro is
                // added, so the first woken pulse executes the combat state.
                if (ShouldEnterAggroStateAfterDirectAttack(
                        HasAggro,
                        FSM.GetCurrentState() == FSM.GetState(eFSMStateType.AGGRO)))
                    FSM.SetCurrentState(eFSMStateType.AGGRO);

                // Damage is an event, so wake combat immediately without
                // increasing the ordinary idle/travel AI cadence.
                NextThinkTick = GameLoop.GameLoopTime;
            }
        }

        public static bool ShouldEnterAggroStateAfterDirectAttack(bool hasAggro, bool alreadyInAggroState) =>
            hasAggro && !alreadyInAggroState;

        protected virtual void ConvertDamageToAggroAmount(GameLiving attacker, int damage)
        {
            if (attacker is GameNPC NpcAttacker && NpcAttacker.Brain is ControlledMobBrain controlledBrain)
            {
                damage = controlledBrain.ModifyDamageWithTaunt(damage);

                int aggroForOwner = (int)(damage * 0.15);

                if (aggroForOwner == 0)
                {
                    AddToAggroList(controlledBrain.Owner, 1);
                    AddToAggroList(NpcAttacker, Math.Max(2, damage));
                }
                else
                {
                    AddToAggroList(controlledBrain.Owner, aggroForOwner);
                    AddToAggroList(NpcAttacker, damage - aggroForOwner);
                }
            }
            else
                AddToAggroList(attacker, damage);
        }

        public const int GROUP_DEFENSE_ASSIST_RADIUS = 2000;

        public static GameLiving GroupMemberForCombat(GameLiving living)
        {
            if (living is GamePlayer or GameBot) return living;
            // Only the actual main pet of a player/bot. Never walk through a
            // companion's Owner and accidentally attribute its pet to the human.
            if (living is GameNPC { Brain: ControlledMobBrain { Owner: GameLiving owner } } &&
                owner is GamePlayer or GameBot && owner.ControlledBrain?.Body == living)
                return owner;
            return living;
        }

        /// <summary>
        /// Wakes only nearby members of the victim's exact group. Being close by
        /// is never sufficient on its own, so solo bots and unrelated groups do
        /// not chain-aggro from another character's fight.
        /// </summary>
        public static void NotifyNearbyGroupBots(GameLiving victim, AttackData ad)
        {
            GameLiving groupMember = GroupMemberForCombat(victim);
            // Attached sub-pets also enlist their human-led raid in PvP. The
            // existing autonomous and PvE membership rules stay unchanged.
            GameLiving pvpMember = CompanionPvpEngagement.Character(victim);
            GamePlayer pvpLeader = pvpMember as GamePlayer ?? CompanionPvpEngagement.Leader(pvpMember);
            bool companionSubPet = pvpMember != groupMember && CompanionPvpEngagement.Enemy(pvpLeader, ad?.Attacker);
            if (companionSubPet) groupMember = pvpMember;
            Group group = groupMember?.Group;
            if (group == null || ad?.Attacker is not GameLiving attacker ||
                !attacker.IsAlive || !group.IsInTheGroup(groupMember))
                return;

            // Record the encounter synchronously so even a very short roadside
            // fight pauses autonomous travel for whole-party recovery afterward.
            AutonomousBotGroupCoordinator.MarkCombatObserved(group);

            foreach (GameLiving member in group.GetMembersInTheGroup())
            {
                if (member == victim || member is not GameBot bot ||
                    companionSubPet && CompanionPvpEngagement.Leader(bot) != pvpLeader ||
                    bot.Group != group || !group.IsInTheGroup(bot) ||
                    !bot.IsAlive || bot.ObjectState != GameObject.eObjectState.Active ||
                    bot.CurrentRegionID != victim.CurrentRegionID ||
                    !bot.IsWithinRadius(victim, GROUP_DEFENSE_ASSIST_RADIUS) ||
                    bot.Brain is not BotBrain brain)
                    continue;

                brain.OnGroupMemberAttacked(victim, ad);
            }
            if (groupMember is GameBot raidVictim)
                foreach (GameLiving member in AutonomousRealmRaid.ClaimNearbyDefenseBroadcast(raidVictim, GameLoop.GameLoopTime))
                    if (member is GameBot helper && helper.Group != group && helper.IsAlive && helper.ObjectState == GameObject.eObjectState.Active && !helper.IsOnStableMasterRoute &&
                        helper.CurrentRegionID == victim.CurrentRegionID && helper.IsWithinRadius(victim, GROUP_DEFENSE_ASSIST_RADIUS) &&
                        helper.Brain is BotBrain helperBrain)
                        helperBrain.OnGroupMemberAttacked(victim, ad);
        }

        public void OnGroupMemberAttacked(GameLiving victim, AttackData ad)
        {
            Group group = Body?.Group;
            GameLiving groupMember = GroupMemberForCombat(victim);
            if (CompanionPvpEngagement.RecordThreat(BotBody, victim, ad))
                groupMember = CompanionPvpEngagement.Character(victim);
            bool sisterParty = groupMember is GameBot other && other.Group != group &&
                AutonomousRealmRaid.SameExpedition(BotBody, other);
            if (group == null || groupMember == null || (!sisterParty && (groupMember.Group != group || !group.IsInTheGroup(groupMember))) ||
                !group.IsInTheGroup(Body) ||
                groupMember.CurrentRegionID != Body.CurrentRegionID ||
                victim.CurrentRegionID != Body.CurrentRegionID ||
                !Body.IsWithinRadius(victim, GROUP_DEFENSE_ASSIST_RADIUS) ||
                ad?.Attacker is not GameLiving attacker || !attacker.IsAlive ||
                !GameServer.ServerRules.IsAllowedToAttack(Body, attacker, true))
                return;
            if (sisterParty && (BotBody.IsOnStableMasterRoute || Body.CurrentZone == null || Body.CurrentZone != attacker.CurrentZone ||
                !PathfindingProvider.Instance.HasLineOfSight(Body.CurrentZone, new(Body.X,Body.Y,Body.Z),
                    new(attacker.X,attacker.Y,attacker.Z),PathfindingProvider.Instance.DefaultFilters))) return;

            switch (ad.AttackResult)
            {
                case eAttackResult.Blocked:
                case eAttackResult.Evaded:
                case eAttackResult.Fumbled:
                case eAttackResult.HitStyle:
                case eAttackResult.HitUnstyled:
                case eAttackResult.Missed:
                case eAttackResult.Parried:
                    PlayerLedPullCoordinator.OnGroupThreat(groupMember);
                    AutonomousDefensivePull.OnThreat(groupMember, attacker);
                    if (sisterParty) AutonomousDefensivePull.OnThreat(BotBody, attacker);
                    AddToAggroList(attacker, attacker.EffectiveLevel + ad.Damage + ad.CriticalDamage);
                    break;
            }

            if (HasAggro)
            {
                if (sisterParty) AutonomousBotGroupCoordinator.MarkCombatObserved(group);
                // Like a direct hit, a nearby group-defense event must wake a
                // resting bot now, not wait for its next idle planning turn.
                // Membership/range/attack legality were checked above.
                if (BotBody?.IsRecoveryResting == true)
                    BotBody.WakeRecoveryRest();
                NextThinkTick = GameLoop.GameLoopTime;
                if (FSM.GetState(eFSMStateType.AGGRO) != FSM.GetCurrentState())
                    FSM.SetCurrentState(eFSMStateType.AGGRO);
            }
        }

        #endregion

        #region Brain Core

        public bool IsHealer;
        public bool AlreadyCheckedHeals;
        // Owner 2026-10-30: a small random reaction time (BotReactionDelay), rolled once per fight and once per injury.
        private bool _reactionFightStarted, _reactionHurtSeen;
        private long _engageReadyAt, _healReadyAt, _retargetReadyAt;
        private GameLiving _forcedTarget;
        private readonly List<GameLiving> _companionCandidates = new();

        /// <summary>
        /// Owner 2026-11-16: the bot takes <paramref name="target"/> and keeps it, over its aggro list, its stickiness and whoever
        /// attacks it, as a companion does with an order to assist (see the forced target in the combat decision). It has no time
        /// limit: it ends when the target dies, leaves the region or is not a live object any more, when the bot lets it go (a
        /// target it dropped as unreachable or stalemated) or when the bot dies.
        /// </summary>
        public void ForceTarget(GameLiving target)
        {
            if (target == null || Body?.IsAlive != true)
                return;
            _forcedTarget = target;
        }

        private GameLiving CurrentForcedTarget()
        {
            GameLiving target = _forcedTarget;
            if (target == null)
                return null;
            if (!Body.IsAlive || !target.IsAlive || target.ObjectState != GameObject.eObjectState.Active ||
                target.CurrentRegion != Body.CurrentRegion || _autonomousWorldController?.IgnoresTarget(target) == true)
            {
                _forcedTarget = null;
                return null;
            }
            return target;
        }

        private GameLiving _retargetCandidate;
        private long _nextPriorityTauntTick;
        private long _nextDeployablePetTick;
        private long _nextCombatProgressTick;
        private long _nextMaintenanceBuffTick;
        private long _nextSongTwistTick;
        // A Minstrel twists only between one pull and the next: the tick of its last fight (0 once it has travelled since).
        private long _lastSongCombatTick;
        private const int TwistBetweenPullsMilliseconds = 120_000;
        private bool _companionPerformerBuffBatch;
        private long _lastPerformerFollowTick = long.MinValue;
        private long _nextInstrumentKitCheck;
        private long _nextNecromancerCommandTick;
        private int _activeTwistedSongId;
        private readonly Dictionary<int, SpellLine> _knownSpellLines = new();
        private GamePlayer _subscribedAssistedPlayer;
        private GameLiving _orderedPullTarget;
        private bool _returnToFormationAfterPull;
        private GamePlayer _activityTrackedLeader;
        private int _leaderLastX;
        private int _leaderLastY;
        private int _leaderLastZ;
        private long _leaderLastActiveTick;
        private long _temporaryCompanionLastActionTick;
        private bool _ambientWanderMovement;
        private long _nextExchangeCheckTick;
        private long _nextMerchantServiceTick;
        private long _pendingExchangeListTick;
        private DbInventoryItem _pendingExchangeItem;
        private int _pendingExchangePrice;
        private AutonomousWorldBotController _autonomousWorldController;
        private long _nextFidelityCheckTick;
        private long _nextNaturalMobWakeTick;
        private eAutonomousFidelity _cachedFidelity = eAutonomousFidelity.Efficient;
        /// <summary>Owner 2026-11-17: read by /checkbot; null until the brain has run an autonomous turn.</summary>
        internal AutonomousWorldBotController AutonomousController => _autonomousWorldController;

        public GamePlayer AssistedPlayer => BotBody?.PlayerGroupLeader ?? BotBody?.Owner;
        public override int ThinkInterval { get; set; } = 500;

        private const int IDLE_WANDER_CYCLE_MS = 12_000;

        public BotBrain() : base()
        {
            FSM = new FSM();
            FSM.Add(new BotState_Idle(this));
            FSM.Add(new BotState_Follow(this));
            FSM.Add(new BotState_Aggro(this));
            FSM.Add(new BotState_Passive(this));
            FSM.SetCurrentState(eFSMStateType.IDLE);
        }

        public override bool Start()
        {
            if (!base.Start())
                return false;

            // Track the current player leader for formation and group defense.
            RebindAssistedPlayer();

            return true;
        }

        public override bool Stop()
        {
            // Unregister from owner attack events
            if (_subscribedAssistedPlayer != null)
                GameEventMgr.RemoveHandler(_subscribedAssistedPlayer, GameLivingEvent.AttackedByEnemy, new DOLEventHandler(OnOwnerAttacked));
            _subscribedAssistedPlayer = null;

            if (base.Stop())
            {
                ClearAggroList();
                return true;
            }

            return false;
        }

        /// <summary>
        /// Called when the bot's owner is attacked by an enemy.
        /// Adds the attacker to the aggro list and transitions to AGGRO state.
        /// </summary>
        /// <param name="ad">The attack data</param>
        public virtual void OnOwnerAttacked(AttackData ad)
        {
            GamePlayer leader = AssistedPlayer;
            if (leader != null)
                OnGroupMemberAttacked(leader, ad);
        }

        public void RebindAssistedPlayer()
        {
            GamePlayer next = AssistedPlayer;
            if (_subscribedAssistedPlayer == next)
                return;
            if (_subscribedAssistedPlayer != null)
                GameEventMgr.RemoveHandler(_subscribedAssistedPlayer, GameLivingEvent.AttackedByEnemy, new DOLEventHandler(OnOwnerAttacked));
            _subscribedAssistedPlayer = next;
            ResetLeaderActivity(next);
            // GamePlayer.OnAttackedByEnemy performs one group-scoped broadcast.
            // Do not subscribe every bot independently or the same attack would
            // be processed twice by player-led companions.
        }

        public virtual bool OrderPull(GameLiving target)
        {
            if (target == null || !target.IsAlive || !CanAggroTarget(target))
                return false;

            if (BotBody?.IsTemporaryCompanionRestLocked == true)
                return false;

            if (BotPartyRoles.IsSupport(BotBody))
            {
                _orderedPullTarget = null;
                _returnToFormationAfterPull = false;
                ClearAggroList();
                Body.StopAttack();
                Body.TargetObject = null;
                if (!UsesDefensiveOnlyPet)
                    Body.ControlledBrain?.Disengage();
                FSM.SetCurrentState(eFSMStateType.FOLLOW);
                return false;
            }

            _orderedPullTarget = target;
            _returnToFormationAfterPull = BotBody?.IsPlayerLedGroup == true;
            AddToAggroList(target, Math.Max(100, target.EffectiveLevel * 10));
            FSM.SetCurrentState(eFSMStateType.AGGRO);
            AttackMostWanted();
            return true;
        }

        /// <summary>The assist order itself, run on this brain's own think turn (see <see cref="AssistPlayerAttack"/>).</summary>
        private void AssistPlayerAttackNow(GameLiving target)
        {
            // Owner 2026-12-19: a companion does not follow its player onto a target no bot gains anything by fighting.
            if (IsUselessTarget(target)) return;
            CompanionEngagementMode.RememberPull(AssistedPlayer, target);
            if (!CompanionEngagementMode.Allows(Body, target)) return;
            if (CompanionPvpEngagement.Enemy(CompanionPvpEngagement.Leader(Body), target))
                BotBody.WakeTemporaryCompanionRest();
            if (BotPartyRoles.IsSupport(BotBody))
            {
                TryCommandCompanionDruidPet(target);
                HoldSupportCombat();
                NextThinkTick = GameLoop.GameLoopTime;
                return;
            }
            if (ActiveOrderedPullTarget != target || !HasAggro)
            {
                if (BotBody.IsRecoveryResting) BotBody.WakeRecoveryRest();
                OrderPull(target);
                NextThinkTick = GameLoop.GameLoopTime;
            }
        }

        public virtual void PrepareForTankPull()
        {
            _orderedPullTarget = null;
            _returnToFormationAfterPull = false;
            ClearAggroList();
            Body.StopAttack();
            Body.StopFollowing();
            Body.TargetObject = null;
            Body.ControlledBrain?.Disengage();
            Body.ControlledBrain?.Follow(Body);
            if (Body.IsCasting && Body.castingComponent?.SpellHandler?.Spell?.IsHarmful == true && !PvpControlInFlight)
                Body.StopCurrentSpellcast();
        }

        /// <summary>
        /// Owner 2026-11-25: a release must drop every combat remnant, not only the path and the follow.
        /// A forced target, an ordered pull, a pet still engaged or a cast could pull the bot away from the
        /// keep again after the teleport. This is the full reset used by the release path.
        /// </summary>
        public virtual void ClearCombatResidue()
        {
            _forcedTarget = null;
            _retargetCandidate = null;
            PrepareForTankPull();
            Body.StopMoving();
            if (Body.IsCasting)
                Body.StopCurrentSpellcast();
        }

        public virtual void CancelOrderedPull(GameLiving target)
        {
            if (_orderedPullTarget != target) return;
            _orderedPullTarget = null;
            _returnToFormationAfterPull = false;
            RemoveFromAggroList(target);
            if (!HasAggro)
            {
                Body.StopAttack();
                if (Body.TargetObject == target) Body.TargetObject = null;
                Body.ControlledBrain?.Follow(Body);
                FSM.SetCurrentState(eFSMStateType.FOLLOW);
            }
        }

        internal GameLiving ActiveOrderedPullTarget
        {
            get
            {
                if (_orderedPullTarget?.IsAlive == true &&
                    _orderedPullTarget.ObjectState is GameObject.eObjectState.Active &&
                    CanAggroTarget(_orderedPullTarget))
                    return _orderedPullTarget;

                _orderedPullTarget = null;
                return null;
            }
        }

        private bool UsesDefensiveOnlyPet => BotBody?.CharacterClass != null &&
            AutonomousPetSupport.IsDefensiveOnlyPetClass((eCharacterClass)BotBody.CharacterClass.ID, BotBody.Group?.MemberCount > 1);

        /// <summary>
        /// Owner 2026-12-06: a Bard in a group, companion or gamebot, keeps its instrument through a fight to sing the
        /// endurance regeneration song, so it fights with its spells and not with its weapon. Pure.
        /// </summary>
        public static bool BardKeepsCombatSong(bool isBard, bool grouped) => isBard && grouped;

        // Class role, not pet ownership: includes Runemaster/Wizard as well as
        // summoners. Melee hybrids and archers retain their own combat policy.
        public static bool PrefersSpellRange(ICharacterClass characterClass, bool grouped = false, bool autonomous = false) =>
            characterClass?.ID == (int)eCharacterClass.Minstrel && !grouped && !autonomous ||
            // Owner 2026-11-16: a Bard in a group keeps its instrument in a fight, to sing the endurance regeneration song
            // (a song ends when the instrument leaves the hand), so it fights with its spells and not with its weapon.
            BardKeepsCombatSong(characterClass?.ID == (int)eCharacterClass.Bard, grouped) ||
            characterClass?.ClassType == eClassType.ListCaster &&
            characterClass.ID != (int)eCharacterClass.Valewalker &&
            characterClass.ID != (int)eCharacterClass.Vampiir &&
            // Shamans melee between their nukes (ShamanBotCombatPolicy).
            characterClass.ID != (int)eCharacterClass.Shaman;

        /// <summary>Owner 2026-10-31: a spell caster aimed at a keep door hits it with its staff instead of casting.</summary>
        public static bool CasterHitsDoorWithStaff(bool spellCaster, bool targetIsKeepDoor) => spellCaster && targetIsKeepDoor;

        private bool PrefersCurrentSpellRange() =>
            PrefersSpellRange(BotBody?.CharacterClass, BotBody?.Group?.MemberCount > 1, BotBody?.IsAutonomousWorldBot == true);

        // Owner 2026-10-26: /spawn casters never fight with their staff, neither
        // out of power nor when a monster hits them in melee. They stay at range
        // and keep to instant and uninterruptible spells until they can cast
        // again. Autonomous gamebots keep both melee fallbacks.
        public static bool CasterStaffMeleeAllowed(bool temporaryCompanion, bool autonomous) =>
            !temporaryCompanion || autonomous;

        // Owner 2026-12-15 (BossFightTactics): against an epic boss no caster swings its staff, out of power or hit in melee.
        private bool AllowsCasterStaffMelee =>
            CasterStaffMeleeAllowed(BotBody?.IsTemporaryGroupHelper == true, BotBody?.IsAutonomousWorldBot == true) && !BossFightKeeper;

        // Owner 2026-10-26: after a /pull or /grind pull a /spawn caster waits
        // three seconds before its first offensive spell, unless it is hit.
        // Its pet still attacks at once. Autonomous gamebots never wait.
        public const int PullOffenseHoldMilliseconds = 3_000;
        private long _pullOffenseHoldUntilTick;

        public static bool HoldsOffenseAfterPull(bool temporaryCompanion, bool autonomous, bool pureCaster) =>
            temporaryCompanion && !autonomous && pureCaster;

        public static bool PullOffenseStillHeld(long now, long holdUntil, bool underAttack) =>
            now < holdUntil && !underAttack;

        /// <summary>Called when a /pull or /grind pull reaches its fight.</summary>
        public void HoldOffenseAfterPull()
        {
            if (HoldsOffenseAfterPull(BotBody?.IsTemporaryGroupHelper == true, BotBody?.IsAutonomousWorldBot == true,
                    PrefersSpellRange(BotBody?.CharacterClass, grouped: true)))
                _pullOffenseHoldUntilTick = GameLoop.GameLoopTime + PullOffenseHoldMilliseconds;
        }

        // A Theurgist's elementals and an Animist's fire-and-forget shrooms are
        // its attack, cast from pet upkeep rather than the spell selector, so
        // they wait with the caster. Pets already out (and an Animist's main
        // shroom) are not held.
        public static bool IsPullHeldSummon(Spell spell) => spell != null &&
            (spell.SpellType == eSpellType.SummonTheurgistPet || AutonomousPetSupport.IsAnimistFieldTurret(spell.SpellType));

        private bool PullOffenseHeld => _pullOffenseHoldUntilTick != 0 &&
            PullOffenseStillHeld(GameLoop.GameLoopTime, _pullOffenseHoldUntilTick,
                Body.IsBeingInterruptedByOther || RecentDirectAttacker() != null);

        // True when the body already runs the same melee follow NpcStartAttack would
        // issue (its own target, melee weapon, stick distance).
        private bool IsMeleeChasing(GameObject target) =>
            target != null && Body.FollowTarget == target &&
            Body.ActiveWeaponSlot != eActiveWeaponSlot.Distance &&
            Body.movementComponent.MinFollowDistance <= Body.StickMinimumRange;

        private bool UsesMinstrelHybridCombat => BotBody?.IsAutonomousWorldBot == true &&
            BotBody.CharacterClass?.ID == (int)eCharacterClass.Minstrel;

        private bool HoldsExclusiveSupportRole() =>
            BotPartyRoles.IsSupport(BotBody) &&
            ((eCharacterClass?)BotBody?.CharacterClass?.ID != eCharacterClass.Minstrel ||
             RecentDirectAttacker() is not GameLiving attacker ||
             !Body.IsWithinRadius(attacker, Body.MeleeAttackRange + 35));

        private int PlayerLedCasterEngagementRange(GameLiving target)
        {
            if (target == null || BotBody?.IsPlayerLedGroup != true ||
                !PrefersCurrentSpellRange())
                return 0;

            int range = OffensiveApproachRange(target);
            return Math.Max(0, range - 100);
        }

        private bool ApproachPlayerLedPullTarget(GameLiving target)
        {
            int range = PlayerLedCasterEngagementRange(target);
            if (range <= 0 || Body.IsWithinRadius(target, range))
                return false;

            // Walking into range is an intentional combat action; a resting bot
            // ignores follow orders.
            BotBody.WakeRecoveryRest();
            Body.StopAttack();
            if (!UsesDefensiveOnlyPet && LeaderIsFighting(target))
                CommandPetAttack(target);
            else
                Body.ControlledBrain?.Follow(Body);
            (int minDistance, int maxDistance) = PlayerLedApproachFollowDistances(range);
            Body.Follow(target, minDistance, maxDistance);
            return true;
        }

        /// <summary>
        /// Follow distances for walking a caster into range of a player-led
        /// target. The stop distance is just inside spell range. The maximum is
        /// how far away the target may be while we still chase it. It must not
        /// be the spell range: native follow gives up at once when the target
        /// is beyond the maximum, which left casters standing still whenever
        /// the target was more than a few units out of range.
        /// </summary>
        public static (int MinDistance, int MaxDistance) PlayerLedApproachFollowDistances(int engagementRange) =>
            (Math.Clamp(engagementRange - 100, 160, short.MaxValue), MAX_AGGRO_LIST_DISTANCE);

        /// <summary>True when the human leader, or the leader's own pet, is already fighting this target.</summary>
        private bool LeaderIsFighting(GameLiving target) =>
            target != null && PlayerLedPullCoordinator.FindLeaderTarget(AssistedPlayer) == target;

        /// <summary>
        /// The one combat target this bot's pet should have for this decision.
        /// Several owner systems (pull orders, protection, the last attacker,
        /// threat) can name different enemies in the same turn, and each changed
        /// order used to cancel the pet's current cast. The pet therefore keeps
        /// its current, still-valid target, and switches only when:
        /// - the owner has an explicit ordered pull target (a leader/pull
        ///   command), or
        /// - the current target has died, left, become illegal, or been mezzed, or
        /// - the candidate is attacking the owner while the current target is
        ///   attacking neither the owner nor the pet (the pet peels for its owner).
        /// None of these can alternate between two enemies.
        /// </summary>
        public GameLiving ResolvePetCombatTarget(GameLiving candidate)
        {
            if (candidate == null || Body.ControlledBrain is not ControlledMobBrain petBrain)
                return candidate;

            GameLiving current = petBrain.OrderedAttackTarget;
            if (current == null || current == candidate || candidate == ActiveOrderedPullTarget)
                return candidate;

            if (!IsValidPetCombatTarget(petBrain.Body, current))
                return candidate;

            bool candidateAttacksOwner = candidate.TargetObject == Body;
            bool currentAttacksOwnerOrPet = current.TargetObject == Body || current.TargetObject == petBrain.Body;
            return candidateAttacksOwner && !currentAttacksOwnerOrPet ? candidate : current;
        }

        public static bool IsValidPetCombatTarget(GameNPC pet, GameLiving target) =>
            pet != null && target?.IsAlive == true &&
            target.ObjectState == GameObject.eObjectState.Active &&
            target.CurrentRegion == pet.CurrentRegion &&
            !target.IsMezzed &&
            pet.IsWithinRadius(target, MAX_AGGRO_LIST_DISTANCE) &&
            CompanionEngagementMode.Allows(pet, target) &&
            GameServer.ServerRules.IsAllowedToAttack(pet, target, true);

        /// <summary>Orders the pet onto the resolved target; repeated identical orders are ignored by the pet brain.</summary>
        private void CommandPetAttack(GameLiving candidate)
        {
            GameLiving target = ResolvePetCombatTarget(candidate);
            if (target != null)
                Body.ControlledBrain?.Attack(target);
        }

        private void ResetLeaderActivity(GamePlayer leader)
        {
            _activityTrackedLeader = leader;
            _leaderLastX = leader?.X ?? 0;
            _leaderLastY = leader?.Y ?? 0;
            _leaderLastZ = leader?.Z ?? 0;
            _leaderLastActiveTick = GameLoop.GameLoopTime;
            _temporaryCompanionLastActionTick = GameLoop.GameLoopTime;
        }

        private void ObserveLeaderActivity()
        {
            GamePlayer leader = AssistedPlayer;
            if (leader == null || leader != _activityTrackedLeader)
            {
                ResetLeaderActivity(leader);
                return;
            }

            long dx = leader.X - _leaderLastX;
            long dy = leader.Y - _leaderLastY;
            long dz = leader.Z - _leaderLastZ;
            bool changedPosition = dx * dx + dy * dy + dz * dz >= 64;
            bool activelyPlaying = leader.IsMoving || changedPosition || leader.InCombat || leader.IsAttacking ||
                                   (leader.IsCasting && leader.castingComponent?.SpellHandler?.Spell?.IsHarmful == true);
            if (activelyPlaying)
                _leaderLastActiveTick = GameLoop.GameLoopTime;

            _leaderLastX = leader.X;
            _leaderLastY = leader.Y;
            _leaderLastZ = leader.Z;

            GameBot bot = BotBody;
            bool companionActing = bot?.IsTemporaryGroupHelper == true &&
                ((bot.IsMoving && !CanSettleForCompanionRest(bot, leader)) || bot.InCombat || bot.IsAttacking || HasAggro ||
                 ActiveOrderedPullTarget != null ||
                 (bot.IsCasting || bot.castingComponent?.HasPendingSkillRequests == true) &&
                 !BotSongTwistPolicy.HasMobileSongCast(bot));
            if (companionActing)
                _temporaryCompanionLastActionTick = GameLoop.GameLoopTime;
        }

        internal void MarkTemporaryCompanionRestActivity()
        {
            if (BotBody?.IsTemporaryGroupHelper == true)
                _temporaryCompanionLastActionTick = GameLoop.GameLoopTime;
        }

        private static bool CanSettleForCompanionRest(GameBot bot, GamePlayer leader) =>
            bot != null && BotRestRecovery.CanSettleForRest(
                bot.IsTemporaryGroupHelper, bot.IsAutonomousWorldBot,
                leader?.IsAlive == true && bot.Group == leader.Group &&
                    bot.CurrentRegionID == leader.CurrentRegionID && bot.IsWithinRadius(leader, 350),
                leader?.IsMoving != false,
                BotRestRecovery.HasAnyResourceDeficit(bot.Health, bot.MaxHealth,
                    bot.Mana, bot.MaxMana, bot.Endurance, bot.MaxEndurance));

        public void EnforceCompanionEngagementRange()
        {
            if (CompanionEngagementMode.DefensiveLeader(Body) == null) return;
            foreach (GameLiving target in AggroList.Keys)
                if (!CompanionEngagementMode.Allows(Body, target)) RemoveFromAggroList(target);
            if (ActiveOrderedPullTarget is GameLiving order && !CompanionEngagementMode.Allows(Body, order))
                CancelOrderedPull(order);
            if (Body.TargetObject is GameLiving current && !CompanionEngagementMode.Allows(Body, current))
            {
                Body.StopAttack();
                Body.StopFollowing();
                if (Body.castingComponent?.SpellHandler?.Spell?.IsHarmful == true) Body.StopCurrentSpellcast();
                Body.TargetObject = null;
            }
        }

        private bool TryMaintainTemporaryCompanionRest()
        {
            GameBot bot = BotBody;
            if (bot?.IsTemporaryGroupHelper != true || bot.IsAutonomousWorldBot || !bot.IsPlayerLedGroup)
                return false;

            GamePlayer leader = AssistedPlayer;
            CabalistRestDiagnostics.Observe(bot, leader);
            bool atPlayer = leader?.IsAlive == true && bot.Group == leader.Group &&
                            leader.CurrentRegionID == bot.CurrentRegionID && bot.IsWithinRadius(leader, 350);
            bool movementBlocksRest = !CanSettleForCompanionRest(bot, leader) && (leader == null || AutonomousRestPolicy.MovementBlocksRest(
                bot.IsMoving,
                leader.IsMoving,
                _ambientWanderMovement));
            bool combatOrOrderBlocksRest = leader?.IsAttacking == true ||
                                           (leader?.IsCasting == true &&
                                            leader.castingComponent?.SpellHandler?.Spell?.IsHarmful == true) ||
                                           ActiveOrderedPullTarget != null ||
                                           PlayerLedPullCoordinator.IsWaiting(bot) ||
                                           BotRestRecovery.BlocksRest(bot);

            bool shouldRest = BotRestRecovery.ShouldTemporaryCompanionRest(
                true,
                atPlayer,
                movementBlocksRest,
                combatOrOrderBlocksRest,
                GameLoop.GameLoopTime,
                BotRestRecovery.LatestRestActivityTick(
                    _leaderLastActiveTick,
                    _temporaryCompanionLastActionTick),
                bot.Health,
                bot.MaxHealth,
                bot.Mana,
                bot.MaxMana,
                bot.Endurance,
                bot.MaxEndurance);

            if (!shouldRest)
            {
                bot.WakeTemporaryCompanionRest();
                return false;
            }

            // Stop the old formation order once the quiet/combat gates permit
            // recovery, including before upkeep queues a non-mobile buff.
            bot.StopFollowing();
            bot.StopMovingOnPath();
            bot.StopMoving();

            // Required class buffs and permanent-pet/Bonedancer-army upkeep get
            // one chance before the rest transition. This prevents the old
            // sit-wake-sit cycle between maintenance casts. A successful cast
            // records companion activity and must finish before a new two-second
            // quiet window can qualify the bot for rest.
            if (TryRunTemporaryCompanionRequiredMaintenance())
                return true;

            _ambientWanderMovement = false;
            bool resting = bot.BeginTemporaryCompanionRest();
            if (resting && IsClassicSongClass(bot))
                TryMaintainClassicSongTwist();
            return resting;
        }

        private bool TryRunTemporaryCompanionRequiredMaintenance()
        {
            GameBot bot = BotBody;
            if (bot?.IsTemporaryGroupHelper != true || !bot.IsAlive || bot.InCombat || HasAggro)
                return false;

            // A missing real class buff is required upkeep. The normal
            // selection/cost/cooldown checks remain authoritative; CastSpell
            // clears an existing rest lock only after one valid request is selected.
            if (TryMaintainTravelAndClassBuffs())
                return true;

            eCharacterClass characterClass = (eCharacterClass)bot.CharacterClass.ID;
            if (!AutonomousPetSupport.OwnsPetUpkeep(characterClass))
                return false;

            // Main pets and Bonedancer armies must not remain absent merely
            // because their owner is recovering. Animist combat turrets are not
            // in OwnsPetUpkeep and therefore cannot wake an idle resting bot.
            return AutonomousPetSupport.Maintain(
                bot,
                null,
                ref _nextDeployablePetTick,
                out _);
        }

        private bool TryMaintainTemporaryCompanionBonedancerArmy()
        {
            GameBot bot = BotBody;
            if (bot == null || HasAggro ||
                !AutonomousPetSupport.NeedsTemporaryCompanionBonedancerArmyUpkeep(bot))
            {
                return false;
            }

            // This gate exists only for ephemeral /spawn Bonedancers. It runs
            // before owner-follow/rest can indefinitely defer the level-15+
            // commander replacement and subordinate summon. Persistent
            // autonomous gamebots remain on their existing maintenance path.
            return AutonomousPetSupport.Maintain(
                bot,
                null,
                ref _nextDeployablePetTick,
                out _);
        }

        // Owner 2026-10-29: no aura of any kind outside combat. A Reaver's pulsing damage aura kept hitting every monster in
        // its 350 radius after the fight, so the bot stayed "in combat" for good and never walked on (30 of 47 fifteen-minute
        // stalls in a 5.5 hour run). Harmful pulses are ended as soon as nothing is fighting the bot.
        private void EndHarmfulPulsesOutOfCombat()
        {
            if (Body == null || Body.ActivePulseSpells.IsEmpty || HasAggro)
                return;
            foreach (ECSPulseEffect pulse in Body.effectListComponent.GetPulseEffects()
                         .Where(effect => effect?.SpellHandler?.Spell is { IsPulsing: true, IsHarmful: true } &&
                                          !effect.IsEnding && !effect.IsEnded)
                         .ToList())
                pulse.End();
        }

        private void FollowFormation(bool ambientWander = false)
        {
            // Any FOLLOW entry or support path must honor a temporary caster's
            // non-mobile speed cast, even if the leader leaves IDLE range while
            // those three seconds are in progress.
            if (CompanionFollowPolicy.NativeTravelSpeedCastInProgress(BotBody))
                return;
            // The traveling-performer preflight may already have issued this
            // turn's path. Do not calculate a duplicate raid formation path.
            if (_lastPerformerFollowTick == GameLoop.GameLoopTime)
                return;
            if (!ambientWander)
                _ambientWanderMovement = false;

            GamePlayer leader = AssistedPlayer;
            if (leader == null || leader.CurrentRegion != Body.CurrentRegion)
            {
                _ambientWanderMovement = false;
                return;
            }
            if (!ambientWander && CompanionHealerCombatHold.Holds(BotBody, leader))
            {
                // Stop a formation walk already under way; other movement is left alone.
                if (Body.IsMoving && CompanionFollowPolicy.HasFormationOrder(BotBody))
                    Body.StopMoving();
                return;
            }

            bool tightInterior = Body.CurrentRegion?.IsDungeon == true;
            bool companionTravel = CompanionFollowPolicy.Applies(BotBody);
            // Do not run native owner-follow and formation orders concurrently.
            if (companionTravel) Body.StopFollowing();
            if (CompanionRaid.IsMember(BotBody))
            {
                // Stable, distinct slots for all 39 companions. Surface projection
                // and PathTo keep nearby slots from becoming walks through walls.
                // During a player keep siege a squad holds its own post instead (CompanionRaidSiege).
                var post = CompanionRaidSiege.FormationOverride(BotBody);
                var raidPoint = post ?? TemporaryGroupStableTravel.FormationPoint(leader, Math.Max(0, Body.GroupIndex - 1));
                if (post == null) raidPoint = CompanionFollowPolicy.FormationDestination(BotBody, raidPoint);
                _ambientWanderMovement = false;
                var point = new Point3D((int)raidPoint.X, (int)raidPoint.Y, (int)raidPoint.Z);
                if (Body.GetDistanceTo(point) > 35)
                {
                    CompanionFollowPolicy.BeginFormation(BotBody, raidPoint);
                    Body.PathTo(raidPoint, Body.MaxSpeed);
                }
                return;
            }
            AutonomousFormation.Offset formation = ambientWander
                ? AutonomousFormation.ForIdleWander(BotBody.Name, tightInterior, (int)(GameLoop.GameLoopTime / IDLE_WANDER_CYCLE_MS))
                : AutonomousFormation.For(BotBody.Name, tightInterior);
            double radians = formation.AngleDegrees * Math.PI / 180d;
            var destination = new Point3D(
                leader.X + (int)Math.Round(Math.Cos(radians) * formation.Distance),
                leader.Y + (int)Math.Round(Math.Sin(radians) * formation.Distance),
                leader.Z);
            if (companionTravel && !ambientWander && leader.CurrentZone != null)
            {
                Vector3 floor = CompanionFollowPolicy.FormationDestination(BotBody, new(destination.X, destination.Y, destination.Z));
                destination = new Point3D((int)floor.X, (int)floor.Y, (int)floor.Z);
            }
            int arrivalTolerance = ambientWander ? 12 : 20;
            if (Body.GetDistanceTo(destination) > arrivalTolerance)
            {
                if (companionTravel && !ambientWander)
                    CompanionFollowPolicy.BeginFormation(BotBody, new(destination.X, destination.Y, destination.Z));
                short speed = ambientWander
                    ? (short)Math.Clamp(Body.MaxSpeed * 2 / 5, 60, Body.MaxSpeed)
                    : Body.MaxSpeed;
                _ambientWanderMovement = ambientWander;
                if (companionTravel && !ambientWander)
                    Body.PathTo(destination, speed);
                else
                    Body.WalkTo(destination, speed);
            }
            else if (!Body.IsMoving)
                _ambientWanderMovement = false;
        }

        private void OnOwnerAttacked(DOLEvent e, object sender, EventArgs args)
        {
            if (args is AttackedByEnemyEventArgs attackArgs)
                OnOwnerAttacked(attackArgs.AttackData);
        }

        /// <summary>Owner 2026-12-02: a duelling bot fights only its partner and ignores its group,
        /// objective and normal target selection until the duel ends.</summary>
        private bool TryThinkDuel()
        {
            if (BotBody?.DuelPartner is not GameLiving partner)
                return false;

            if (!BotBody.IsAlive || !partner.IsAlive)
            {
                BotBody.StopDuel();
                return true;
            }

            // Owner 2026-12-02: pets take part in the duel. Normal upkeep is skipped while
            // TryThinkDuel owns the pulse, so command the existing pet tree against the
            // partner here; GameDuel.SideOf lets a companion's pet attack its owner.
            AutonomousPetSupport.Maintain(BotBody, partner, ref _nextDeployablePetTick, out _);

            if (Body.TargetObject != partner)
                Body.TargetObject = partner;

            if (!Body.IsCasting)
            {
                if (!Body.IsWithinRadius(partner, Body.attackComponent.AttackRange + 100))
                    Body.Follow(partner, (short) 100, (short) 3_000);
                else if (Body.IsMoving)
                    Body.StopMoving();

                if (!Body.IsAttacking)
                    Body.StartAttack(partner);

                CheckSpells(eCheckSpellType.Offensive);
            }

            return true;
        }

        public void StartDuel(GameLiving partner)
        {
            if (partner == null)
                return;

            ClearAggroList();
            Body.StopAttack();
            Body.StopCurrentSpellcast();
            Body.StopFollowing();
            Body.TargetObject = partner;
            AddToAggroList(partner, 1_000);
            FSM.SetCurrentState(eFSMStateType.AGGRO);
            Body.StartAttack(partner);
        }

        public void EndDuel()
        {
            Body.StopAttack();
            Body.StopCurrentSpellcast();
            Body.StopFollowing();
            Body.TargetObject = null;
            ClearAggroList();
            FSM.SetCurrentState(eFSMStateType.IDLE);
        }

        /// <summary>One think turn of this brain; <see cref="Think"/> wraps it (BotBrain.AssistOrders.cs).</summary>
        private void ThinkOwnTurn()
        {
            if (TryThinkDuel())
                return;

            // Refresh the client-only seated pose after mobile songs, movement
            // and combat have settled; state changes send their own TCP update.
            BotBody?.UpdateSittingForClient();

            BotEmotes.Tick(BotBody);
            DropStaleEnemyTarget();
            LeaveFinishedAggroState();
            LogCompanionState();
            if (!HasAggro && Body != null && !Body.InCombat)
                _reactionFightStarted = false;
            bool nativeSpeedTravelStarted;
            if (CompanionFollowPolicy.ObserveAndCancelBuffs(BotBody, out nativeSpeedTravelStarted))
            {
                _nextMaintenanceBuffTick = 0;
                _nextDeployablePetTick = 0;
            }
            // A parked companion may have just completed a no-missing-buffs
            // scan. On the first moving owner pulse, check native group speed
            // immediately instead of waiting for that idle-scan backoff.
            if (nativeSpeedTravelStarted)
                _nextMaintenanceBuffTick = 0;
            EnforceCompanionEngagementRange();
            GameLiving nearbyPull = CompanionEngagementMode.NearbyPull(BotBody);
            if (nearbyPull != null && CanAggroTarget(nearbyPull)) AssistPlayerAttack(nearbyPull);
            AlreadyCheckedHeals = false;
            if (!HasAggro && GameLoop.GameLoopTime >= _nextPoisonSupplyTick)
            {
                _nextPoisonSupplyTick = GameLoop.GameLoopTime + 2_000;
                BotPoisonSupply.Maintain(BotBody);
            }
            AutonomousSummonActivity.RecoverOwner(BotBody);
            BotAnimistPolicy.RestoreEncounterTarget(BotBody);
            ObserveLeaderActivity();
            EndHarmfulPulsesOutOfCombat();
            CompanionStealth.Maintain(BotBody);
            AutonomousAmbushStealth.Maintain(BotBody);
            WatchPetFocusShield();
            WatchHarmfulAura();
            BotBody?.WakeRecoveryRestIfCombatBlocked();
            BotBody?.EnsureRestRegenerationTimers();

            if (AutonomousStuckWatchdog.Observe(BotBody))
                return;

            AutonomousBotRealmAbilities.UseActives(BotBody);

            // Once a stable ticket has boarded, its waypoint chain exclusively
            // owns movement until the final point. No ordinary bot subsystem is
            // allowed to issue a competing follow, cast, pet, or combat order.
            if (BotBody?.IsOnStableMasterRoute == true)
            {
                ThinkInterval = 1_500 + BotBody.ObjectID % 350;
                BotBody.MaintainStableMasterRoute();
                if (BotBody.IsMovingOnPath || BotBody.CurrentPathPoint != null)
                    return;
                BotBody.TryCompleteStableMasterRouteAfterArrival();
                return;
            }

            // Level-50 autonomous equipment maintenance runs only outside combat, casting and travel.
            BotBody?.TryMaintainLevel50Equipment();

            CompanionPvpEngagement.Observe(BotBody);
            // Owner 2026-11-25 (rule 2): a group member with a control spell answers a pet on its healer even when it is not itself
            // fighting yet; the check is cheap and only runs when such a pet exists.
            if (BotBody?.IsAutonomousWorldBot == true && BotBody.Group != null && !HasAggro && !Body.InCombat &&
                AutonomousPetTargeting.PetHarassingHealer(BotBody) != null && TryPvpCrowdControl())
                return;
            // Goal 11: a /raid 40 or /raid 80 on a keep siege works its squad job (rams, engines) on its own.
            if (CompanionRaidSiege.Think(this))
                return;

            // Frontier enemies take priority over rally/follow/rest and optional
            // buffs, even on a PvE task. Horse travel above stays authoritative.
            if (BotBody?.IsAutonomousWorldBot == true && !BotBody.IsPlayerLedGroup)
            {
                _autonomousWorldController ??= new AutonomousWorldBotController();
                if (_autonomousWorldController.TryEngageFrontierThreat(this))
                {
                    ThinkInterval = AutonomousFidelityPolicy.IntervalMilliseconds(eAutonomousThinkMode.Combat,
                        CurrentFidelity(), AutonomousBotRegistry.PopulationForBrainTick);
                    FSM.Think();
                    return;
                }
            }

            if (AutonomousDefensivePull.Hold(BotBody))
            {
                if (!Body.IsCasting) CheckHeals();
                return;
            }

            // A Necromancer servant's long self-buff is cast by the zombie,
            // not the shade. Hold the shade's already-issued route while that
            // native servant command is queued/casting so tether-follow cannot
            // drag the zombie out of its cast. This is deliberately below
            // stable travel and combat-aware: damage or a live combat order
            // releases it immediately, and the unchanged goal controller
            // resumes the route as soon as the buff completes.
            if (TryHoldForNecromancerServantSelfBuff())
                return;

            ClearIdleOwnedPetTarget();

            if (BotBody?.IsTemporaryGroupHelper == true &&
                (BotBody.TryReturnTemporaryCompanionToLeader() || TryResurrectCompanionOwner()))
                return;

            // The player walks on out of combat: stop resting, casting and upkeep at once and follow.
            // A performer keeps its own mobile-song job below, which already follows.
            if (CompanionFollowPolicy.DropsActivityToFollow(BotBody) && !IsClassicSongClass(BotBody))
            {
                BotBody.WakeTemporaryCompanionRest();
                if (BotBody.IsCasting && !BotSongTwistPolicy.HasMobileSongCast(BotBody))
                    BotBody.StopCurrentSpellcast();
                MarkTemporaryCompanionRestActivity();
                FollowFormation();
                return;
            }

            if (PlayerLedPullCoordinator.IsWaiting(BotBody))
            {
                // The tank alone owns the approach. Waiting allies may heal or
                // buff, but cannot chase or send a pet ahead of first contact.
                // A companion that was recovering before the pull must stand
                // immediately; it must never retain the sitting pose in combat.
                if (BotBody.IsRecoveryResting)
                    BotBody.WakeTemporaryCompanionRest();
                if (!CheckHeals()) CheckSpells(eCheckSpellType.Defensive);
                return;
            }

            // The player's mesmerize, stun or root joins the fight on another monster of the pack (owner 2026-10-29).
            GameLiving leaderTarget = PlayerLedPullCoordinator.FindLeaderTarget(AssistedPlayer) ??
                PlayerLedPullCoordinator.FindLeaderControlFight(AssistedPlayer, BotBody);
            if (leaderTarget != null && PlayerLedPullCoordinator.Available(BotBody, AssistedPlayer) &&
                Body.IsWithinRadius(leaderTarget, GROUP_DEFENSE_ASSIST_RADIUS))
                AssistPlayerAttack(leaderTarget);

            if (BotBody?.TryApplyEndgameCompanionUpgrade() == true)
                return;

            WakeNearbyNaturalAggroBrains();

            // Narrow failsafe for an ephemeral /spawn companion whose owner's
            // completed portal/region transfer was not observed by its event.
            // Persistent bots and ordinary player group members never enter it.
            if (TemporaryGroupStableTravel.EnsureOwnerTransferCohesion(BotBody))
                return;

            // A used-up self bladeturn goes back up as soon as nothing is fighting
            // the bot, before rest and the rest of the upkeep (gamebots and companions).
            if (TryRestoreSelfBladeturn())
                return;

            if (TryMaintainTemporaryCompanionBonedancerArmy())
                return;

            // A parked /spawn party rests before optional songs, chants, buffs,
            // pet upkeep, or ambient roleplay can claim the AI turn. Combat,
            // pull orders, owner movement, resurrection/return travel, and full
            // recovery all release the lock and continue through normal AI.
            // Persistent autonomous playerbots never enter this branch.
            if (TryMaintainTemporaryCompanionRest())
                return;

            eAutonomousThinkMode mode = CurrentThinkMode();
            eAutonomousFidelity fidelity = CurrentFidelity();
            if (BotBody != null)
                BotBody.AutonomousFidelity = fidelity;
            // Set the cadence before any autonomous handler can return. Movement
            // remains continuous in the movement service between decisions.
            int interval = AutonomousFidelityPolicy.IntervalMilliseconds(mode, fidelity, AutonomousBotRegistry.PopulationForBrainTick);
            ThinkInterval = mode == eAutonomousThinkMode.Combat
                ? interval
                : AutonomousFidelityPolicy.Stagger(interval, BotBody?.DatabaseID ?? Body?.ObjectID ?? 0);
            // Owner 2026-11-11: a gamebot of an autonomous group going through its buffs thinks every second until the sequence ends.
            if (BotBody?.IsAutonomousWorldBot == true && !BotBody.IsPlayerLedGroup)
                ThinkInterval = AutonomousFidelityPolicy.BuffSequenceInterval(ThinkInterval, GameLoop.GameLoopTime < _buffSequenceUntil);

            // The forty-five minute goal watchdog is about a bot that has made
            // neither combat nor economic/XP progress. Record active fighting
            // at a coarse cadence so movement alone cannot hide a dead goal and
            // combat itself does not create per-frame persistence traffic.
            if (mode == eAutonomousThinkMode.Combat && BotBody?.IsAutonomousWorldBot == true &&
                (BotBody.InCombatInLast(15_000) || BotBody.ControlledBrain?.Body?.InCombatInLast(15_000) == true) &&
                GameLoop.GameLoopTime >= _nextCombatProgressTick)
            {
                _nextCombatProgressTick = GameLoop.GameLoopTime + 15_000 + BotBody.ObjectID % 2_000;
                AutonomousStuckWatchdog.MarkProgress(BotBody, eAutonomousProgressKind.Combat);
            }

            // Classic song classes rotate only learned, level-valid chants.
            // Every pulse is started through the ordinary spell handler and
            // therefore keeps its real instrument, power and interruption rules.
            // Grouped performers favor this support job; solo levelers never let
            // twisting displace their own immediate combat response.
            // A parked /spawn performer completes its ordinary buff pass before
            // another song can consume the cast slot. The batch flag below
            // keeps the song paused across the normal 1.75s buff backoff; a
            // moving owner releases it immediately for travel songs instead.
            bool companionPerformerBuffPriority = IsStationaryTemporaryCompanionPerformer();
            if (companionPerformerBuffPriority &&
                !BotRestRecovery.DeferOptionalCasterUpkeep(BotBody) &&
                TryMaintainTravelAndClassBuffs())
                return;

            // Owner 2026-11-12: the twist below returns ahead of the buff pass on almost every turn, so a Bard never cast its concentration
            // buffs. The pass goes first for an autonomous song class (it casts nothing while the party walks, in a fight or while the
            // bot rests, and waits 1.75 s after a cast and 8 s after an empty scan); the songs go on in between.
            if (IsBard() && BotBody?.IsAutonomousWorldBot == true && !BotBody.IsPlayerLedGroup && !BotBody.IsTemporaryGroupHelper &&
                !BotRestRecovery.DeferOptionalCasterUpkeep(BotBody) && TryMaintainTravelAndClassBuffs())
                return;

            FollowTravelingCompanionPerformer();
            if (TryMaintainClassicSongTwist())
                return;

            // Instant tank chants must not consume the attack/follow turn.
            TryMaintainTankChant();

            // A failed level-one summon/buff must never starve the world goal
            // controller.  The affected primary caster-pet classes postpone
            // upkeep while acquiring or following a route, then resume normal
            // pet/buff behavior at the destination or as soon as combat starts.
            bool movementFirstPetClass = BotBody != null &&
                AutonomousPetSupport.ShouldPrioritizeWorldMovement(
                    (eCharacterClass)BotBody.CharacterClass.ID,
                    BotBody.IsAutonomousWorldBot,
                    BotBody.IsTemporaryGroupHelper,
                    BotBody.IsPlayerLedGroup,
                    mode == eAutonomousThinkMode.Combat,
                    BotBody.IsMoving,
                    !string.IsNullOrWhiteSpace(BotBody.PersistentRecord?.CurrentCampId),
                    BotBody.PersistentRecord?.Activity);
            // Owner 2026-11-12: the primary caster-pet classes skip the buff pass while they have no camp, which is every RvR party, so
            // they never buffed at the muster. While their party waits for its buffs they run the pass (and the pet upkeep) like the rest.
            if (movementFirstPetClass &&
                (AutonomousBotGroupCoordinator.IsBuffHold(BotBody) || AutonomousBattlegroundSquads.HoldsForBuffs(BotBody)))
                movementFirstPetClass = false;
            bool requiredBonedancerArmyUpkeep =
                AutonomousPetSupport.NeedsBonedancerArmyUpkeep(BotBody);
            bool requiredPrimaryPetUpkeep =
                AutonomousPetSupport.NeedsPrimaryPetUpkeep(BotBody);

            // A dungeon corridor pull is already committed after rest/readiness
            // checks. Do not let optional travel buffs repeatedly consume its
            // first combat turn. Missing primary pets still take their normal
            // upkeep path, and the combat FSM retains healing/casting rules.
            if (BotBody?.IsAutonomousWorldBot == true && !BotBody.IsPlayerLedGroup &&
                Body.CurrentZone?.IsDungeon == true && HasCommittedDungeonPull && !Body.InCombat &&
                !requiredPrimaryPetUpkeep && !requiredBonedancerArmyUpkeep &&
                Body.TargetObject is GameLiving { IsAlive: true } dungeonPull)
            {
                if (dungeonPull.CurrentRegion == Body.CurrentRegion &&
                    FSM.GetCurrentState()?.StateType == eFSMStateType.AGGRO)
                {
                    FSM.Think();
                    return;
                }
            }

            // Persistent world bots and temporary /spawn companions share this
            // conservative maintenance pass. It uses only learned spells and
            // real equipment, and never refreshes routine buffs in combat.
            bool deferCasterUpkeep = BotRestRecovery.DeferOptionalCasterUpkeep(BotBody);
            if (!companionPerformerBuffPriority && !movementFirstPetClass && !deferCasterUpkeep && !TooFarFromLeaderToBuff() &&
                TryMaintainTravelAndClassBuffs())
                return;

            // Adopt a live target from our own pet before optional pet upkeep.
            // Previously this ran after Maintain(), so a pet heal/buff/summon
            // could consume every owner turn while a Hunter's pet fought alone.
            GameLiving ownedPetTarget = BotBody?.IsAutonomousWorldBot == true && !BotBody.IsPlayerLedGroup
                ? AutonomousPetSupport.ActiveOwnedPetCombatTarget(BotBody)
                : null;
            if (ownedPetTarget != null && CanDefendAgainst(ownedPetTarget))
            {
                AddToAggroList(ownedPetTarget, Math.Max(1, ownedPetTarget.EffectiveLevel));
                EnterOwnedPetCombatState(FSM);
            }

            GameLiving orderedPullTarget = ActiveOrderedPullTarget;
            // While a caster walks into spell range its pet waits with it,
            // unless the human leader (or the leader's pet) is already fighting
            // that target: then the pet joins the fight immediately.
            bool closingOnPullTarget = orderedPullTarget != null &&
                                       PlayerLedCasterEngagementRange(orderedPullTarget) is int range && range > 0 &&
                                       !Body.IsWithinRadius(orderedPullTarget, range) &&
                                       !LeaderIsFighting(orderedPullTarget);
            GameLiving petCombatTarget = UsesDefensiveOnlyPet || closingOnPullTarget
                ? null
                : ResolvePetCombatTarget(orderedPullTarget ?? Body?.TargetObject as GameLiving ?? ownedPetTarget);
            bool archerCombatOwnsPetUpkeep = BotBody?.CharacterClass != null &&
                BotRangedCombat.CombatOwnsArcherPetUpkeep(
                    (eCharacterClass)BotBody.CharacterClass.ID,
                    petCombatTarget?.IsAlive == true,
                    Body.InCombat,
                    Body.IsAttacking,
                    Body.attackComponent?.AttackState == true &&
                    Body.ActiveWeaponSlot == eActiveWeaponSlot.Distance);
            bool requiredPetUpkeep = requiredPrimaryPetUpkeep || requiredBonedancerArmyUpkeep;
            // A missing primary pet (or a missing Bonedancer subordinate) is
            // combat equipment, not an optional buff. Always allow that legal
            // summon attempt. The archer guard suppresses only routine upkeep
            // on an existing pet, so stale targets can never leave a Hunter
            // permanently petless while traveling.
            if ((!archerCombatOwnsPetUpkeep || requiredPetUpkeep) &&
                (BotAnimistPolicy.AppliesTo(BotBody) || requiredPetUpkeep ||
                 (!movementFirstPetClass && !deferCasterUpkeep)) &&
                AutonomousPetSupport.Maintain(Body, petCombatTarget, ref _nextDeployablePetTick, out _,
                    PullOffenseHeld ? spell => !IsPullHeldSummon(spell) : null))
                return;

            // A controlled pet may reach the camp first while its persistent
            // owner loses a stale/expired aggro entry. Re-adopt only the live
            // target that this bot's own pet tree is already fighting. The
            // ordinary ranged-caster or bow policy below then closes to its
            // proper attack range; it never turns a caster into a melee bot.
            // Player-led persistent bots still publish bot-only group metadata
            // for the launcher. The human leader is never serialized there.
            if (BotBody?.IsAutonomousWorldBot == true && BotBody.IsPlayerLedGroup)
                AutonomousBotGroupCoordinator.Pulse(BotBody);

            if (TryHandleAutonomousMerchantService())
                return;

            if (TryHandleAutonomousRealmExchange())
                return;

            if (BotBody?.IsAutonomousWorldBot == true && !BotBody.IsPlayerLedGroup)
            {
                _autonomousWorldController ??= new AutonomousWorldBotController();
                if (_autonomousWorldController.Tick(this))
                {
                    // A decision that just started a fight (a route or camp pull) thinks again at the
                    // combat cadence. The travel/planning interval chosen above (up to ~10 s for a
                    // standing bot far from players) outlasted the aggro state's 6 s first-contact
                    // window, so the pull expired unthrown and was re-issued forever: 1,479 such
                    // loops (186 bot-hours) in run 9, 2026-10-06.
                    if (mode != eAutonomousThinkMode.Combat && HasAggro)
                        ThinkInterval = AutonomousFidelityPolicy.IntervalMilliseconds(eAutonomousThinkMode.Combat,
                            fidelity, AutonomousBotRegistry.PopulationForBrainTick);
                    return;
                }
            }

            FSM.Think();
        }

        private bool TryHoldForNecromancerServantSelfBuff()
        {
            GameBot owner = BotBody;
            if (owner?.ControlledBrain is not NecromancerPetBrain servantBrain ||
                servantBrain.Body?.IsAlive != true || !servantBrain.HasPendingSelfBuffCommand ||
                ActiveOrderedPullTarget?.IsAlive == true ||
                BotRestRecovery.BlocksRest(owner) || CompanionFollowPolicy.DropsActivityToFollow(owner))
            {
                return false;
            }

            if (owner.IsMoving)
                owner.StopMoving();
            if (servantBrain.Body.IsMoving)
                servantBrain.Body.StopMoving();
            return true;
        }

        public static void EnterOwnedPetCombatState(FSM fsm)
        {
            // FSM.SetCurrentState always runs Exit, even for the same state.
            // Aggro.Exit stops the pending bow/cast attack and clears aggro.
            // Re-adopting our pet's opponent is not a new combat transition.
            // Keep this local to bot pet adoption; other FSM users retain their
            // intentional exit/re-entry semantics.
            if (fsm.GetCurrentState() != fsm.GetState(eFSMStateType.AGGRO))
                fsm.SetCurrentState(eFSMStateType.AGGRO);
        }

        private void ClearIdleOwnedPetTarget()
        {
            if (Body?.TargetObject == null || Body.InCombat || Body.IsAttacking || Body.IsCasting || HasAggro ||
                Body.ControlledBrain?.Body?.InCombat == true)
                return;

            if (Body.TargetObject == Body || IsOwnedPetTreeTarget(Body.ControlledBrain, Body.TargetObject, 0))
                Body.TargetObject = null;
        }

        private static bool IsOwnedPetTreeTarget(IControlledBrain brain, GameObject target, int depth)
        {
            if (brain?.Body == null || depth > 3)
                return false;
            if (brain.Body == target)
                return true;

            IControlledBrain[] children = brain.Body.ControlledNpcList;
            if (children == null)
                return false;
            foreach (IControlledBrain child in children)
                if (IsOwnedPetTreeTarget(child, target, depth + 1))
                    return true;
            return false;
        }

        /// <summary>
        /// Real clients wake APlayerVicinityBrain mobs through object-create
        /// packets. GameBots have no client, so they explicitly keep only nearby
        /// hostile brains awake. The mob still discovers and attacks the bot via
        /// StandardMobBrain.CheckNpcAggro using its database-authored range,
        /// con/faction checks, LoS, leash and combat FSM.
        /// </summary>
        private void WakeNearbyNaturalAggroBrains()
        {
            GameBot bot = BotBody;
            long now = GameLoop.GameLoopTime;
            if (bot == null || now < _nextNaturalMobWakeTick)
                return;

            _nextNaturalMobWakeTick = now + 1_250 + bot.ObjectID % 500;
            if (!bot.IsAlive || bot.ObjectState != GameObject.eObjectState.Active ||
                bot.IsOnStableMasterRoute || bot.IsStealthed ||
                bot.effectListComponent.ContainsEffectForEffectType(eEffect.Shade))
                return;

            foreach (GameNPC npc in bot.GetNPCsInRadius(StandardMobBrain.MAX_AGGRO_DISTANCE))
            {
                // A scripted encounter boss is woken by a raider nearby as by a player, aggressive or not: run 29 (2026-10-20),
                // Galladoria's Olcasgean slept as a statue with all four primals dead and 264 raiders at its staging, because
                // only its own (sleeping) brain starts the timer that wakes it.
                if (npc is IGameEpicNpc && npc.IsAlive && npc.ObjectState == GameObject.eObjectState.Active && npc != bot)
                {
                    npc.OnAutonomousBotNearby();
                    continue;
                }
                if (npc == bot || !npc.IsAlive || npc.ObjectState != GameObject.eObjectState.Active ||
                    npc is GameTaxi or GameTrainingDummy || npc.Brain is not StandardMobBrain brain ||
                    brain.AggroLevel <= 0 || brain.AggroRange <= 0 ||
                    !npc.IsWithinRadius(bot, brain.AggroRange) || !brain.CanAggroTarget(bot))
                    continue;

                npc.OnAutonomousBotNearby();
            }
        }

        private string _lastBetweenTaskPurchaseAssignment = string.Empty; // Ordinary vendor purchase throttle only.

        // How long the merchant handler still waits before its next turn (diagnostics of a bot standing at a merchant).
        internal long MerchantServiceWaitMilliseconds => Math.Max(0, _nextMerchantServiceTick - GameLoop.GameLoopTime);

        private long _nextArrivedServiceWarning;
        internal bool TryUseArrivedAutonomousService(GameNPC service)
        {
            if (service?.ObjectState != GameObject.eObjectState.Active || BotBody == null ||
                !BotBody.IsWithinRadius(service, GS.ServerProperties.Properties.WORLD_PICKUP_DISTANCE)) return false;
            // The world controller already selected a reachable merchant and stopped
            // beside it. Use that exact merchant on this turn; another AI action can
            // otherwise postpone the ordinary merchant pulse indefinitely.
            if (service is GameMerchant merchant && service is not RealmExchangeBroker)
                return TryHandleAutonomousMerchantService(merchant);
            if (service is not RealmExchangeBroker broker) return false;
            bool handled = TryHandleAutonomousRealmExchange(broker);
            if (handled)
            {
                _nextArrivedServiceWarning = GameLoop.GameLoopTime + 60_000;
                return true;
            }
            if (_nextArrivedServiceWarning == 0)
                _nextArrivedServiceWarning = GameLoop.GameLoopTime + 60_000;
            if (GameLoop.GameLoopTime >= _nextArrivedServiceWarning)
            {
                _nextArrivedServiceWarning = GameLoop.GameLoopTime + 60_000;
                log.Warn($"AUTONOMOUS_SERVICE_BLOCKED bot=\"{BotBody.Name}\" id={BotBody.DatabaseID} service=\"{broker.Name}\" " +
                    $"alive={BotBody.IsAlive} grouped={BotBody.Group != null} combat={BotBody.InCombat} " +
                    $"attacking={BotBody.IsAttacking} casting={BotBody.IsCasting} moving={BotBody.IsMoving} " +
                    $"capital={BotBody.CurrentRegion?.IsCapitalCity} inventoryPhase={AutonomousObjectiveAssignments.WantsBetweenTaskInventory(BotBody)} " +
                    $"expired={AutonomousObjectiveAssignments.BetweenTaskServiceExpired(BotBody)} cooldown={GameLoop.GameLoopTime < _nextExchangeCheckTick}");
            }
            return false;
        }

        private bool TryHandleAutonomousRealmExchange(RealmExchangeBroker arrivedBroker = null)
        {
            using var _section = NavQueryProfile.Section("Brain.Exchange");
            GameBot bot = BotBody;
            long now = GameLoop.GameLoopTime;
            if (bot?.IsAutonomousWorldBot != true || bot.IsTemporaryGroupHelper || bot.IsPlayerLedGroup ||
                bot.Group != null || !bot.IsAlive || bot.InCombat || bot.IsAttacking || bot.IsCasting ||
                bot.IsMoving || bot.CurrentRegion?.IsCapitalCity != true ||
                !AutonomousObjectiveAssignments.WantsBetweenTaskInventory(bot) ||
                AutonomousObjectiveAssignments.BetweenTaskServiceExpired(bot))
            {
                _pendingExchangeItem = null;
                _pendingExchangePrice = 0;
                _pendingExchangeListTick = 0;
                return false;
            }

            RealmExchangeBroker broker = arrivedBroker ?? bot.GetNPCsInRadius((ushort)Math.Clamp(GS.ServerProperties.Properties.WORLD_PICKUP_DISTANCE, 1, ushort.MaxValue))
                .OfType<RealmExchangeBroker>().FirstOrDefault(candidate => candidate.Realm == bot.Realm);
            if (broker == null || broker.Realm != bot.Realm ||
                !bot.IsWithinRadius(broker, GS.ServerProperties.Properties.WORLD_PICKUP_DISTANCE))
                return false;

            if (_pendingExchangeItem != null)
            {
                if (now < _pendingExchangeListTick)
                {
                    bot.StopMoving();
                    return true;
                }

                DbInventoryItem item = _pendingExchangeItem;
                int price = _pendingExchangePrice;
                _pendingExchangeItem = null;
                _pendingExchangePrice = 0;
                _pendingExchangeListTick = 0;
                bool listed = AutonomousBotEconomy.TryList(bot, item, price);
                SetExchangeStatus(bot, listed
                    ? $"Listed {item.Name} on the Realm Exchange"
                    : $"Kept {item.Name} after its listing failed",
                    listed ? $"Real item listed for {price} copper" : "The real inventory item was not removed");
                if (listed)
                    AutonomousObjectiveAssignments.TryCompleteBetweenTaskServicesIfSatisfied(bot);
                _nextExchangeCheckTick = now + 3_000 + Random.Shared.Next(4_001);
                return listed;
            }

            if (now < _nextExchangeCheckTick)
                return false;
            _nextExchangeCheckTick = now + 3_000 + Random.Shared.Next(4_001);

            // Reserve and post the single best item before shopping, so a full
            // 40-slot backpack—not a partially vendored remainder—determines
            // the listing. The world controller routes to a vendor after this
            // slot is occupied and returns here for upgrades only after clearing.
            AutonomousBotEconomy.ListingCandidate candidate = AutonomousBotEconomy.FindValuableListingCandidate(bot);
            if (candidate != null &&
                AutonomousBotEconomy.FindFreeListingSlot(AutonomousBotEconomy.GetOwnerId(bot.DatabaseID)) >= 0)
            {
                int listingPrice = AutonomousBotEconomy.RollListingPrice(candidate.Item);

                // Owner 2026-11-01: bots no longer advertise on the faction chat; the item goes straight to the listing.
                {
                    bool listed = AutonomousBotEconomy.TryList(bot, candidate.Item, listingPrice);
                    if (listed)
                    {
                        SetExchangeStatus(bot, $"Listed {candidate.Item.Name} on the Realm Exchange",
                            $"Real item listed for {listingPrice} copper");
                        AutonomousObjectiveAssignments.TryCompleteBetweenTaskServicesIfSatisfied(bot);
                    }
                    return listed;
                }
            }

            AutonomousBotEconomy.PurchaseCandidate purchase = AutonomousBotEconomy.IsBackpackFull(bot)
                ? null : AutonomousBotEconomy.FindBestUsefulExchangePurchase(bot);
            if (purchase != null)
            {
                int paidCopper = purchase.Item.SellPrice;
                if (AutonomousBotEconomy.TryBuy(bot, purchase.Item))
                {
                    bool equipped = AutonomousBotEconomy.TryEquipPurchasedUpgrade(bot, purchase);
                    SetExchangeStatus(bot,
                        equipped ? $"Bought and equipped {purchase.Item.Name}" : $"Bought {purchase.Item.Name} from the Realm Exchange",
                        $"Paid {paidCopper} copper from real saved coin");
                    AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Money);
                    AutonomousObjectiveAssignments.TryCompleteBetweenTaskServicesIfSatisfied(bot);
                    _nextExchangeCheckTick = now + 3_000 + Random.Shared.Next(4_001);
                    return true;
                }
            }

            // Another buyer can remove the prospective upgrade while this bot
            // travels here. Do not keep routing to a stale cached service for
            // another five minutes when the actual broker has nothing to do.
            AutonomousBotEconomy.MarkEconomyChanged(bot.DatabaseID);
            return false;
        }

        /// <summary>
        /// Executes only after an autonomous persistent bot has physically reached an ordinary
        /// merchant.  Routing remains the world-controller's responsibility; this method has no
        /// movement side effects, cannot affect /spawn helpers, and uses only saved bot inventory
        /// and copper through AutonomousBotEconomy.
        /// </summary>
        private bool TryHandleAutonomousMerchantService(GameMerchant arrivedMerchant = null)
        {
            GameBot bot = BotBody;
            long now = GameLoop.GameLoopTime;
            if (bot?.IsAutonomousWorldBot != true || bot.IsTemporaryGroupHelper || bot.IsPlayerLedGroup ||
                bot.Group != null || !bot.IsAlive || bot.InCombat || bot.IsAttacking || bot.IsCasting || bot.IsMoving ||
                now < _nextMerchantServiceTick || !AutonomousObjectiveAssignments.WantsBetweenTaskInventory(bot) ||
                AutonomousObjectiveAssignments.BetweenTaskServiceExpired(bot))
                return false;

            ushort interactionRadius = (ushort)Math.Clamp(
                GS.ServerProperties.Properties.WORLD_PICKUP_DISTANCE, 1, ushort.MaxValue);
            // Capital service areas contain several merchants inside the old
            // 900-unit lookup ring. FirstOrDefault could therefore select a
            // different, out-of-range merchant while the world controller had
            // correctly parked the bot beside its chosen vendor. The sale then
            // failed forever and the watchdog repeatedly recovered the bot.
            // Consider only merchants the bot can actually interact with and
            // prefer the nearest one; the normal sale/range checks remain the
            // final authority.
            GameMerchant merchant = arrivedMerchant;
            if (merchant == null)
                merchant = bot.GetNPCsInRadius(interactionRadius)
                    .OfType<GameMerchant>()
                    .Where(candidate => candidate.IsWithinRadius(bot, interactionRadius) &&
                                        (candidate.Realm == eRealm.None || candidate.Realm == bot.Realm))
                    .OrderBy(candidate => bot.GetDistanceTo(candidate))
                    .FirstOrDefault();
            if (merchant?.ObjectState != GameObject.eObjectState.Active ||
                !merchant.IsWithinRadius(bot, interactionRadius) ||
                merchant.Realm != eRealm.None && merchant.Realm != bot.Realm)
                return false;

            // Darkness Falls seals buy seal gear here, paid in the bot's own seals (owner 2026-10-30).
            if (merchant is GameDarknessFallsSealsMerchant sealMerchant &&
                AutonomousBotEconomy.TryBuySealItem(bot, sealMerchant, out DbInventoryItem sealGear, out int sealsPaid, out bool sealUpgrade))
            {
                SetMerchantStatus(bot, $"Bought {sealGear.Name} from {merchant.Name}", sealUpgrade
                    ? $"Paid {sealsPaid} looted seals for a seal gear upgrade"
                    : $"Paid {sealsPaid} looted seals for an item to sell; no seal upgrade left to save for");
                AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Inventory);
                AutonomousObjectiveAssignments.TryCompleteBetweenTaskServicesIfSatisfied(bot);
                _nextMerchantServiceTick = now + 3_000;
                return true;
            }

            if (bot.Inventory?.AllItems.Any(i=>BotSiegeRuntime.IsSupply(i.Id_nb))==true)
            {
                int repairKits=BotSiegeRuntime.TryRestockRepairKits(bot,merchant);
                if (repairKits>0)
                {
                    SetMerchantStatus(bot,$"Restocked {repairKits} siege repair kits", "Paid from saved coins; topped up to five at the current merchant");
                    AutonomousObjectiveAssignments.TryCompleteBetweenTaskServicesIfSatisfied(bot);
                    _nextMerchantServiceTick=now+30_000;
                    return true;
                }
            }

            eWorldServiceKind? service = AutonomousBotEconomy.GetNeededService(bot);
            int usedSlots = bot.Inventory?.CountSlots(true, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) ?? 0;
            int capacity = (int)eInventorySlot.LastBackpack - (int)eInventorySlot.FirstBackpack + 1;
            if (service == eWorldServiceKind.Vendor || usedSlots >= capacity)
            {
                DbInventoryItem trash = AutonomousBotEconomy.FindVendorTrashCandidate(bot);
                if (trash != null && AutonomousBotEconomy.TrySellToVendor(bot, merchant, trash, out long earned))
                {
                    SetMerchantStatus(bot, $"Sold {trash.Name} to {merchant.Name}", $"Received {earned} saved copper from a real vendor");
                    AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Money);
                    AutonomousObjectiveAssignments.TryCompleteBetweenTaskServicesIfSatisfied(bot);
                    _nextMerchantServiceTick = now + 3_000;
                    return true;
                }
            }

            // Legacy full bags can contain a still-useful equipment upgrade.
            // Wear it first, without discarding or vending it; the displaced
            // piece becomes an ordinary backpack candidate on the next pulse.
            if (usedSlots >= capacity &&
                AutonomousBotEconomy.TryEquipBestOwnedUpgrade(bot, out DbInventoryItem equippedUpgrade))
            {
                SetMerchantStatus(bot, $"Equipped {equippedUpgrade.Name} before clearing the backpack",
                    "The replaced equipment remains in the real inventory for appraisal");
                AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Inventory);
                AutonomousObjectiveAssignments.TryCompleteBetweenTaskServicesIfSatisfied(bot);
                _nextMerchantServiceTick = now + 3_000;
                return true;
            }

            // An old character may carry 40 non-vendorable quest/reputation
            // objects indefinitely. Clear expendable backpack items only
            // after it reaches a merchant and no ordinary sale exists.
            // Equipped and swappable gear, instruments and money stay intact.
            if (usedSlots >= capacity &&
                AutonomousBotEconomy.TryClearBlockedBackpackAtMerchant(bot, true, out int discarded))
            {
                SetMerchantStatus(bot, $"Cleared {discarded} blocked backpack items at {merchant.Name}",
                    "No backpack item could be sold; combat gear, instruments and saved copper were kept");
                AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Inventory);
                AutonomousObjectiveAssignments.TryCompleteBetweenTaskServicesIfSatisfied(bot);
                _nextMerchantServiceTick = now + 30_000;
                return true;
            }

            if (_lastBetweenTaskPurchaseAssignment != bot.PersistentRecord.ObjectiveAssignmentId &&
                AutonomousBotEconomy.TryBuyUsefulVendorUpgrade(bot, merchant, out DbInventoryItem purchased, out long spent))
            {
                _lastBetweenTaskPurchaseAssignment = bot.PersistentRecord.ObjectiveAssignmentId;
                SetMerchantStatus(bot, $"Bought {purchased.Name} from {merchant.Name}", $"Spent {spent} saved copper on a legal equipment upgrade");
                AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Money);
                AutonomousObjectiveAssignments.TryCompleteBetweenTaskServicesIfSatisfied(bot);
                _nextMerchantServiceTick = now + 30_000 + Random.Shared.Next(30_001);
                return true;
            }

            // The merchant picked above is the nearest one, and in a capital that is often not the dye merchant the world controller
            // walked the bot to (2026-10-28: 16 bots stood a minute beside a dye merchant while the nearest merchant, which sells no
            // dye, took every turn and its 20-40 s wait). Every merchant in reach gets the dye step.
            GameMerchant dyeMerchant = null;
            int dyed = 0;
            long dyeSpent = 0;
            foreach (GameMerchant candidate in new[] { merchant }.Concat(bot.GetNPCsInRadius(interactionRadius).OfType<GameMerchant>()
                         .Where(other => other != merchant && other.ObjectState == GameObject.eObjectState.Active &&
                                         other.IsWithinRadius(bot, interactionRadius) &&
                                         (other.Realm == eRealm.None || other.Realm == bot.Realm))
                         .OrderBy(other => bot.GetDistanceTo(other))))
            {
                if (AutonomousBotDyeing.TryDyeAtMerchant(bot, candidate, out dyed, out dyeSpent))
                {
                    dyeMerchant = candidate;
                    break;
                }
            }
            if (dyeMerchant != null)
            {
                SetMerchantStatus(bot, $"Tinted {dyed} pieces at {dyeMerchant.Name}", $"Spent {dyeSpent} saved copper on cheap dyes");
                AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Money);
                AutonomousObjectiveAssignments.TryCompleteBetweenTaskServicesIfSatisfied(bot);
                _nextMerchantServiceTick = now + 3_000;
                return true;
            }

            _nextMerchantServiceTick = now + 20_000 + Random.Shared.Next(20_001);
            AutonomousBotEconomy.MarkEconomyChanged(bot.DatabaseID);
            return false;
        }

        private static void SetMerchantStatus(GameBot bot, string activity, string progress)
        {
            if (bot?.PersistentRecord == null)
                return;
            bot.PersistentRecord.Activity = activity;
            bot.PersistentRecord.CurrentGoal = "Use a real merchant with finite saved inventory and copper";
            bot.PersistentRecord.ObjectiveProgress = progress;
            bot.PersistentRecord.TargetName = string.Empty;
            bot.PersistentRecord.TravelDestination = bot.CurrentZone?.Description ?? string.Empty;
            bot.MarkAutonomousStateDirty();
        }

        private static void SetExchangeStatus(GameBot bot, string activity, string progress)
        {
            if (bot?.PersistentRecord == null)
                return;
            bot.PersistentRecord.Activity = activity;
            bot.PersistentRecord.CurrentGoal = "Use the Realm Exchange with real inventory and coin";
            bot.PersistentRecord.ObjectiveProgress = progress;
            bot.PersistentRecord.TargetName = string.Empty;
            bot.PersistentRecord.TravelDestination = bot.CurrentZone?.Description ?? string.Empty;
            bot.MarkAutonomousStateDirty();
            AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Objective);
        }

        /// <summary>Owner 2026-11-17: a party's wait for its buffs on the road asks each member for its buff scan now.</summary>
        internal void RequestBuffScan() => _nextMaintenanceBuffTick = 0;

        /// <summary>Owner 2026-11-28: the battleground controller returns its hold status before the brain's
        /// maintenance pass. While the party musters, fetches or regroups, run the member's buff pass here.</summary>
        internal bool MaintainBattlegroundHoldBuffs()
        {
            GameBot bot = BotBody;
            if (bot == null || !bot.IsAlive || bot.IsMoving || bot.InCombat || HasAggro || bot.IsAttacking ||
                bot.IsCasting || bot.IsStunned || bot.IsMezzed || bot.IsSilenced || bot.IsSitting ||
                bot.IsRecoveryResting || bot.IsOnStableMasterRoute)
                return false;
            return TryMaintainTravelAndClassBuffs();
        }

        private bool TryMaintainTravelAndClassBuffs()
        {
            using var _section = NavQueryProfile.Section("Brain.TravelBuffs");
            GameBot bot = BotBody;
            bool waitingForLeader = CompanionFollowPolicy.WaitingForLeaderToStop(bot);
            if (waitingForLeader && !CompanionFollowPolicy.CanStopForNativeTravelSpeed(bot))
                return false;
            // Owner 2026-12-08: on an army's march the aggro list alone does not stop the upkeep (only the speed is cast there).
            if (bot == null || !bot.IsAlive || bot.IsOnStableMasterRoute ||
                AutonomousGroupMarchRoster.FightStopsSpeed(AutonomousGroupMarchRoster.IsArmyMarching(bot, GameLoop.GameLoopTime),
                    bot.InCombat, HasAggro, bot.IsAttacking) ||
                bot.IsCasting || bot.IsStunned || bot.IsMezzed || bot.IsSilenced ||
                bot.castingComponent?.HasPendingSkillRequests == true ||
                GameLoop.GameLoopTime < _nextMaintenanceBuffTick)
                return false;

            bool autonomousPetUpkeep = bot.CharacterClass != null &&
                AutonomousPetSupport.OwnsPetUpkeep((eCharacterClass)bot.CharacterClass.ID);
            List<Spell> known = (bot.MiscSpells ?? [])
                .Concat(bot.InstantMiscSpells ?? [])
                .Where(spell => spell != null && !spell.IsHarmful && spell.Level <= bot.Level &&
                                IsMaintainableClassBuff(spell) && !IsShortCombatShield(spell) &&
                                (!autonomousPetUpkeep ||
                                 spell.Target is not (eSpellTarget.PET or eSpellTarget.CONTROLLED)) &&
                                (spell.Target is not (eSpellTarget.PET or eSpellTarget.CONTROLLED) ||
                                 AutonomousPetSupport.ShouldMaintainRoutinePetBuff(spell, false)) &&
                                (!waitingForLeader || CompanionFollowPolicy.CanStopForNativeTravelSpeed(bot, spell)) &&
                                !BotSongTwistPolicy.IsReservedPulse(bot, spell))
                .DistinctBy(spell => spell.ID)
                .ToList();
            if (known.Count == 0)
            {
                _buffIdleTick = GameLoop.GameLoopTime; // nothing to cast, ever: a settled caster for the party's departure
                CompleteCompanionPerformerBuffBatch(bot);
                return false;
            }

            bool traveling = IsMaintenanceTraveling();
            // Owner 2026-11-12: while the party waits at its muster for the buffs, a member that is standing still is not travelling,
            // whatever its activity text says ("Traveling in group formation" stays on a follower that has reached its slot). Left as
            // it was, this skipped every cast-time buff and never reported the scan as done, so the wait always ran to its cap.
            if (traveling && bot.IsAutonomousWorldBot && !bot.IsMoving && !PartyLeaderIsMoving(bot) &&
                (AutonomousBotGroupCoordinator.IsBuffHold(bot) || AutonomousBattlegroundSquads.HoldsForBuffs(bot)))
                traveling = false;
            // Owner 2026-11-02: "se il leader si sta muovendo, NO BUFF da parte di nessuno (esclusa speed)". While the
            // column is under way nobody stops to buff, and only the speed line keeps pulsing.
            bool leaderMoving = PartyLeaderIsMoving(bot);

            // Native helpful pulses replace one another. Recasting every
            // missing child alternated caster speed and bladeturn indefinitely,
            // stopping Runemasters/Theurgists on each cast before route work.
            // Managed performer/tank chants were already excluded above.
            // Owner 2026-11-15: a gamebot with a group speed pulse keeps it fixed whenever it is not fighting, standing or walking.
            bool holdsSpeed = HoldsGroupSpeed(traveling);
            int maintenancePulse = BotMaintenancePulsePolicy.Choose(known, holdsSpeed);
            // Owner 2026-12-08: "niente buff tra la partenza e l'arrivo" on an army's march (sieges and raids), speed excepted.
            bool armyMarching = AutonomousGroupMarchRoster.IsArmyMarching(bot, GameLoop.GameLoopTime);
            IEnumerable<Spell> candidates = known
                .Where(spell => BotMaintenancePulsePolicy.CanMaintain(spell, maintenancePulse))
                .Where(spell => spell.SpellType != eSpellType.SpeedEnhancement || holdsSpeed)
                .Where(spell => !leaderMoving || spell.SpellType == eSpellType.SpeedEnhancement)
                .Where(spell => AutonomousGroupMarchRoster.ArmyMarchAllowsBuff(armyMarching, spell.SpellType == eSpellType.SpeedEnhancement))
                .OrderBy(spell => BotBuffRules.CastingStep(bot.CharacterClass, spell, holdsSpeed, LivingHasEffect(bot, spell)))
                .ThenByDescending(spell => spell.Value)
                .ThenByDescending(spell => spell.Level);

            GameLiving outOfRangeBuffTarget = null;
            foreach (Spell spell in InPetBuffPasses(candidates))
            {
                if (spell.HasRecastDelay && bot.GetSkillDisabledDuration(spell) > 0)
                    continue;
                if (bot.Mana < bot.PowerCost(spell))
                    continue;
                if (!bot.CanAffordConcentration(spell))
                    continue;
                if (spell.NeedInstrument && !TryEquipRealInstrument(bot, 0))
                    continue;

                // Owner 2026-11-01: "NO buff mentre si è in movimento tra la partenza e la destinazione. Buff solo mentre
                // si aspetta di partire e si è fuori combat." A cast-time buff makes the caster stand still, so a member
                // refreshing six of them fell out of the formation and the party walked on in single file, two thousand
                // units ahead of it. Cast-time buffs are now cast only while standing still, out of combat and not on a
                // route: the muster before departure, the halt, the siege camp. Instant buffs keep their ordinary path.
                // Speed is the one cast-time exception, because it is what carries the party and the leader waits for it.
                // Owner 2026-11-17: while the party waits for its buffs the follower's march mark (renewed every formation turn) no longer
                // forbids the cast.
                if (spell.CastTime > 0 && spell.SpellType != eSpellType.SpeedEnhancement &&
                    (traveling || bot.IsMoving || bot.Group?.LivingLeader?.IsMoving == true ||
                     AutonomousGroupMarchRoster.IsMarching(bot, GameLoop.GameLoopTime) && !AutonomousBotGroupCoordinator.IsBuffHold(bot)))
                    continue;

                GameLiving target = FindMissingMaintenanceTarget(spell);
                if (target == null)
                {
                    outOfRangeBuffTarget ??= FindOutOfRangeBuffTarget(spell);
                    continue;
                }
                // A pet buff just cast whose effect has not shown up yet keeps its
                // old bounded retry window; other missing buffs may go next.
                if (target == bot.ControlledBrain?.Body && spell.ID == _pendingMaintenancePetBuffId &&
                    GameLoop.GameLoopTime < _pendingMaintenancePetBuffUntil)
                    continue;

                bool companionPerformerBuff = IsStationaryTemporaryCompanionPerformer();
                if (companionPerformerBuff)
                    StopTwistedSong();
                GameObject previousTarget = bot.TargetObject;
                if (spell.CastTime > 0)
                {
                    bot.StopMovingOnPath();
                    bot.StopMoving();
                }
                bot.TargetObject = target;
                bool cast = CastCoordinatedBuff(spell, false);
                bot.TargetObject = previousTarget;
                LogCompanionBuff(spell, target, cast);
                if (cast && companionPerformerBuff)
                    _companionPerformerBuffBatch = true;
                bool isMainPetTarget = target == bot.ControlledBrain?.Body;
                // Pet effects can be applied asynchronously. The just-cast pet buff
                // is skipped for 15 seconds unless its effect appears (the
                // Cabalist/Enchanter pile symptom), while the next missing buff
                // follows right after the cast instead of waiting 15 seconds.
                if (cast && isMainPetTarget)
                {
                    _pendingMaintenancePetBuffId = spell.ID;
                    _pendingMaintenancePetBuffUntil = GameLoop.GameLoopTime + 15_000;
                }
                _nextMaintenanceBuffTick = GameLoop.GameLoopTime +
                    (cast ? (isMainPetTarget ? Math.Max(1_750, spell.CastTime + 500) : 1_750) : 5_000);
                if (cast)
                {
                    _buffSequenceUntil = GameLoop.GameLoopTime + AutonomousFidelityPolicy.BuffSequenceHoldMilliseconds;
                    _lastBuffCastTick = GameLoop.GameLoopTime;
                    _lastBuffSpellName = spell.Name;
                    _lastBuffTargetName = target?.Name ?? string.Empty;
                }

                // Persistent world bots must keep their route/goal scheduler
                // alive after a non-combat pet upkeep cast. The native cast
                // pipeline remains authoritative; returning false here merely
                // lets the controller run its normal movement decision for the
                // same pulse. Player-led and temporary companions retain the
                // ordinary action-priority behavior.
                if (cast && isMainPetTarget && bot.IsAutonomousWorldBot &&
                    !bot.IsPlayerLedGroup && !bot.InCombat && !HasAggro)
                    return false;

                return cast;
            }

            // Nothing castable from here, but a group member out of range still needs
            // a buff: walk toward them (not while following a moving leader).
            if (outOfRangeBuffTarget != null && !waitingForLeader && ApproachSupportTarget(outOfRangeBuffTarget))
            {
                LogCompanionBuff(null, outOfRangeBuffTarget, false);
                _nextMaintenanceBuffTick = GameLoop.GameLoopTime + 1_000;
                return true;
            }

            // A complete scan found nothing missing. Avoid rescanning the whole
            // spellbook on every lightweight AI tick.
            _nextMaintenanceBuffTick = GameLoop.GameLoopTime + 8_000;
            // Only a scan that was not held back by a walking party says the buffs are done: with the leader moving the
            // candidates were cut down to the speed line.
            if (!leaderMoving && !waitingForLeader && !traveling)
                _buffIdleTick = GameLoop.GameLoopTime;
            CompleteCompanionPerformerBuffBatch(bot);
            return false;
        }

        private long _buffIdleTick;
        private long _lastBuffCastTick;

        /// <summary>How long a scan that found nothing to cast still counts as "done" (it is repeated at least every 8 s).</summary>
        public const long BuffIdleFreshMilliseconds = 60_000;

        /// <summary>
        /// Owner 2026-11-12: the party's leader waits at the muster until every member has finished its buffs. A member is settled when
        /// its last full buff scan found nothing to cast, no cast came after that scan, and the scan is recent. Pure.
        /// </summary>
        public static bool BuffsSettled(long idleTick, long lastCastTick, long now) =>
            idleTick > lastCastTick && now - idleTick <= BuffIdleFreshMilliseconds;

        /// <summary>
        /// Owner 2026-11-12: "le canzoni del bardo non devono centrare coi buff", "il bardo deve castare i buff a concentrazione" and
        /// "minstrel non ha buff da castare!! neanche skald!!". Of the song classes only the Bard has buffs to cast (concentration buffs).
        /// Its twist ran ahead of the buff pass, so a singing Bard never reached it: the pass now runs first for the Bard (see the call in
        /// Think). The songs themselves are not buffs here, and the Minstrel and the Skald never count for the party's wait.
        /// </summary>
        private bool IsBard() => BotBody?.CharacterClass?.ID == (int)eCharacterClass.Bard;

        private bool HasNoBuffsToCast() => BotBody?.CharacterClass?.ID is (int)eCharacterClass.Minstrel or (int)eCharacterClass.Skald;

        public bool BuffsSettled(long now) => HasNoBuffsToCast() || BuffsSettled(_buffIdleTick, _lastBuffCastTick, now);

        private string _lastBuffSpellName = string.Empty, _lastBuffTargetName = string.Empty;

        /// <summary>For the log: why this member is not settled (ages in seconds, -1 for never).</summary>
        public string BuffDiagnostics(long now)
        {
            GameBot bot = BotBody;
            static int Age(long now, long tick) => tick <= 0 ? -1 : (int)((now - tick) / 1000);
            return $"{bot?.Name}[{bot?.CharacterClass?.Name}] moving={(bot?.IsMoving == true ? 1 : 0)} casting={(bot?.IsCasting == true ? 1 : 0)} " +
                   $"combat={(bot?.InCombat == true || HasAggro ? 1 : 0)} mana={bot?.ManaPercent} idleAge={Age(now, _buffIdleTick)} " +
                   $"castAge={Age(now, _lastBuffCastTick)} last=\"{_lastBuffSpellName}->{_lastBuffTargetName}\" " +
                   $"nextScanIn={(int)Math.Max(-1, (_nextMaintenanceBuffTick - now) / 1000)} " +
                   $"act={(bot?.PersistentRecord?.Activity ?? string.Empty).Replace('"', '\'').Replace(',', ';')}";
        }

        private long _buffSequenceUntil;
        private int _pendingMaintenancePetBuffId;
        private long _pendingMaintenancePetBuffUntil;
        private long _nextSelfBladeturnTick;

        // Owner 2026-11-11: a buff that costs the caster concentration goes on someone's pet only when no player, bot or
        // companion is left to receive a buff the caster can cast now. True while the first pass of the buff upkeep runs.
        private bool _deferPetBuffs;

        private bool DefersPetBuffs(Spell spell) => _deferPetBuffs && spell.IsConcentration;

        /// <summary>
        /// The buff upkeep order twice: the first pass leaves the pets of the group out of every concentration buff, the second
        /// lets them in. A pet therefore only gets a concentration buff once nothing castable is missing on the humanoids
        /// (the concentration check of the caller still decides whether anything is left for it).
        /// </summary>
        private IEnumerable<Spell> InPetBuffPasses(IEnumerable<Spell> ordered)
        {
            List<Spell> spells = ordered.ToList();
            try
            {
                _deferPetBuffs = true;
                foreach (Spell spell in spells)
                    yield return spell;
                _deferPetBuffs = false;
                foreach (Spell spell in spells)
                    yield return spell;
            }
            finally
            {
                _deferPetBuffs = false;
            }
        }

        /// <summary>The self "absorb the next hit" shields: Protecting Spirit, Barrier of Warding, Barrier of Negation and the like.</summary>
        public static bool IsSelfBladeturn(Spell spell) =>
            spell?.SpellType == eSpellType.Bladeturn && spell.Target == eSpellTarget.SELF &&
            !spell.IsPulsing && !spell.IsHarmful;

        /// <summary>Safe to stop for a cast: nothing on the aggro list, not swinging, not busy, not hit in the last 3 seconds.</summary>
        public static bool SelfBladeturnSafe(bool alive, bool hasAggro, bool attacking, bool busy,
            bool crowdControlled, long sinceAttackedMilliseconds) =>
            alive && !hasAggro && !attacking && !busy && !crowdControlled && sinceAttackedMilliseconds >= 3_000;

        /// <summary>
        /// A used-up self bladeturn is recast as soon as it is safe. It used to go
        /// through the general buff upkeep, which waits for the combat flag to
        /// clear, skips offensive casters while they rest, and puts the shield
        /// behind every other long buff, so it came back long after the fight.
        /// </summary>
        private bool TryRestoreSelfBladeturn()
        {
            GameBot bot = BotBody;
            if (bot == null || !bot.IsAlive)
                return false;
            long now = GameLoop.GameLoopTime;
            // Hold the turn while our own shield cast finishes, so a route or
            // follow order cannot cancel it.
            if (bot.IsCasting && IsSelfBladeturn(bot.castingComponent?.SpellHandler?.Spell) && !HasAggro)
                return true;
            if (now < _nextSelfBladeturnTick || bot.IsOnStableMasterRoute ||
                CompanionFollowPolicy.WaitingForLeaderToStop(bot) ||
                !SelfBladeturnSafe(true, HasAggro, bot.IsAttacking,
                    bot.IsCasting || bot.castingComponent?.HasPendingSkillRequests == true,
                    bot.IsStunned || bot.IsMezzed || bot.IsSilenced,
                    now - bot.LastAttackedByEnemyTick))
                return false;

            Spell shield = (bot.MiscSpells ?? []).Concat(bot.InstantMiscSpells ?? [])
                .Where(spell => IsSelfBladeturn(spell) && spell.Level <= bot.Level)
                .OrderByDescending(spell => spell.Level)
                .FirstOrDefault();
            if (shield == null)
            {
                _nextSelfBladeturnTick = now + 10_000;
                return false;
            }
            if (LivingHasEffect(bot, shield) ||
                shield.HasRecastDelay && bot.GetSkillDisabledDuration(shield) > 0 ||
                bot.Mana < bot.PowerCost(shield))
            {
                _nextSelfBladeturnTick = now + 1_000;
                return false;
            }

            if (bot.IsRecoveryResting)
                bot.WakeRecoveryRest();
            if (shield.CastTime > 0)
            {
                bot.StopMovingOnPath();
                bot.StopMoving();
            }
            GameObject previousTarget = bot.TargetObject;
            bot.TargetObject = bot;
            bool cast = CastCoordinatedBuff(shield, false);
            bot.TargetObject = previousTarget;
            _nextSelfBladeturnTick = now + (cast ? Math.Max(1_000, shield.CastTime + 500) : 5_000);
            return cast;
        }

        /// <summary>
        /// A group member (not a pet) within support reach that lacks this group or
        /// single-target buff and is beyond its range, closest first.
        /// </summary>
        private GameLiving FindOutOfRangeBuffTarget(Spell spell)
        {
            Group buffGroup = Body.Group; // read once: the group can disband between two reads
            if (buffGroup == null || spell.IsPulsing ||
                spell.Target is not (eSpellTarget.REALM or eSpellTarget.GROUP))
                return null;
            int range = spell.Target == eSpellTarget.GROUP
                ? Math.Max(350, spell.Range)
                : spell.CalculateEffectiveRange(Body);
            return buffGroup.GetMembersInTheGroup()
                .Where(member => member != Body && member.IsAlive && InSupportReach(member) &&
                    !Body.IsWithinRadius(member, range) && !LivingHasEffect(member, spell))
                .OrderBy(member => Body.GetDistanceTo(member))
                .FirstOrDefault();
        }

        private bool IsStationaryTemporaryCompanionPerformer() =>
            IsTemporaryCompanionPerformer(BotBody) &&
            AssistedPlayer is { IsAlive: true, IsMoving: false } &&
            !BotBody.InCombat && !HasAggro && !BotBody.IsAttacking &&
            !CompanionFollowPolicy.WaitingForLeaderToStop(BotBody);

        private static bool IsTemporaryCompanionPerformer(GameBot bot) =>
            bot is { IsTemporaryGroupHelper: true, IsAutonomousWorldBot: false, IsPlayerLedGroup: true } &&
            IsClassicSongClass(bot);

        private void CompleteCompanionPerformerBuffBatch(GameBot bot)
        {
            if (!_companionPerformerBuffBatch || !IsTemporaryCompanionPerformer(bot))
                return;
            _companionPerformerBuffBatch = false;
            _nextSongTwistTick = 0;
        }

        /// <summary>
        /// A bot of a song class that is not fighting keeps only its speed song, with no twist, standing or walking.
        /// Owner 2026-12-06: a temporary Bard companion moving with its owner is the exception and also twists its
        /// endurance regeneration song. Pure.
        /// </summary>
        public static bool OnlySpeedSongOutOfCombat(bool inCombat, bool movingBardCompanion = false) =>
            !inCombat && !movingBardCompanion;

        private bool TryMaintainClassicSongTwist()
        {
            GameBot bot = BotBody;
            if (!IsClassicSongClass(bot) || !bot.IsAlive || HasResurrectionDuty())
                return false;

            bool temporaryCompanion = IsTemporaryCompanionPerformer(bot);
            bool ownerMoving = temporaryCompanion && AssistedPlayer?.IsMoving == true;
            if (_companionPerformerBuffBatch && temporaryCompanion)
            {
                if (ownerMoving || bot.InCombat || HasAggro || bot.IsAttacking)
                    CompleteCompanionPerformerBuffBatch(bot);
                else
                    return false;
            }

            if (bot.IsOnStableMasterRoute || bot.IsCasting ||
                bot.castingComponent.HasPendingSkillRequests ||
                bot.IsStunned || bot.IsMezzed || bot.IsSilenced ||
                GameLoop.GameLoopTime < _nextSongTwistTick)
                return false;

            bool groupedSupport = bot.Group?.MemberCount > 1;
            if (GameLoop.GameLoopTime >= _nextInstrumentKitCheck)
            {
                _nextInstrumentKitCheck = GameLoop.GameLoopTime + 60_000;
                if (BotStarterInstruments.Ensure(bot) && bot.IsAutonomousWorldBot)
                    AutonomousBotStatusPersistence.Queue(bot, true);
            }
            // Enhanced rest already verifies actual attacks, aggro, harmful
            // casts and pet/group combat. A lingering combat flag after the
            // fight must not stop the resting performer's harmless songs.
            // Owner 2026-12-08: on an army's march the aggro list alone does not stop the speed song (FightStopsSpeed).
            bool immediateCombat = !bot.IsEnhancedResting && AutonomousGroupMarchRoster.FightStopsSpeed(
                AutonomousGroupMarchRoster.IsArmyMarching(bot, GameLoop.GameLoopTime), bot.InCombat, HasAggro, bot.IsAttacking);
            if (immediateCombat)
                _lastSongCombatTick = GameLoop.GameLoopTime;

            // Bard and Skald preserve the last song's child buff, swap back to
            // their legal melee weapon, and fight in both solo and group play.
            // Autonomous Minstrels and grouped companions swap to melee;
            // only the legacy ungrouped companion keeps its ranged posture.
            // None of the three becomes a passive
            // support-only actor merely because a group exists.
            bool minstrelAtRange = !groupedSupport && !UsesMinstrelHybridCombat && (eCharacterClass)bot.CharacterClass.ID == eCharacterClass.Minstrel &&
                                    !IsUnderImmediateMeleePressure();
            // Owner 2026-11-16: a gamebot Bard in a group sings the endurance regeneration song in a fight, instrument in hand, and
            // fights with its spells (PrefersSpellRange). Owner 2026-12-06: a temporary companion Bard does the same, and a grouped
            // Bard keeps the song even when a monster is in melee reach.
            bool bardSingsInCombat = immediateCombat && BardKeepsCombatSong(IsBard(), groupedSupport);
            if (immediateCombat && !minstrelAtRange && !bardSingsInCombat)
            {
                StopTwistedSong();
                SwitchToUsableMeleeWeapon();
                _nextSongTwistTick = GameLoop.GameLoopTime + 1_000;
                return false;
            }

            bool traveling = bot.IsMoving || bot.IsReturningAfterRelease ||
                             bot.Group?.LivingLeader?.IsMoving == true ||
                             bot.PersistentRecord?.Activity?.Contains("travel", StringComparison.OrdinalIgnoreCase) == true ||
                             bot.PersistentRecord?.Activity?.Contains("walking", StringComparison.OrdinalIgnoreCase) == true;

            // Owner 2026-11-12: "Bard, Minstrel, Skald da fermi fuori combat basta che tengano la speed, niente twist" and "anche in movimento fuori combat
            // non serve twistare". A performer out of a fight, standing or walking, keeps its speed song and twists nothing (below): its turns go to
            // the buff pass, and the twist is only for a fight. A companion too (owner 2026-11-15: a companion Bard kept twisting).
            // Owner 2026-12-06: a temporary Bard companion moving with its owner alternates speed and endurance regeneration; every other
            // companion and every stationary Bard keeps the old rule.
            bool movingBardCompanion = temporaryCompanion && IsBard() && ownerMoving && !immediateCombat;
            bool onlySpeedSong = OnlySpeedSongOutOfCombat(immediateCombat, movingBardCompanion);

            IEnumerable<Spell> songCandidates = (bot.MiscSpells ?? [])
                .Concat(bot.InstantMiscSpells ?? [])
                .Where(spell => spell != null && spell.IsPulsing && !spell.IsHarmful &&
                                spell.Level <= bot.Level && IsMaintainableClassBuff(spell) &&
                                bot.Mana >= bot.PowerCost(spell) &&
                                (!ownerMoving || BotSongTwistPolicy.IsCompanionTravelSong(
                                    (eCharacterClass)bot.CharacterClass.ID, spell.SpellType)))
                .DistinctBy(spell => spell.ID)
                .Where(spell => !bardSingsInCombat || spell.SpellType == eSpellType.EnduranceRegenBuff)
                .Where(spell => spell.SpellType != eSpellType.SpeedEnhancement || !immediateCombat && (traveling || groupedSupport || onlySpeedSong));
            if (ownerMoving)
                songCandidates = songCandidates.GroupBy(spell => spell.SpellType)
                    .Select(group => group.OrderByDescending(spell => spell.Level)
                        .ThenByDescending(spell => spell.Value).First());
            List<Spell> songs = songCandidates
                .OrderByDescending(spell => spell.SpellType == eSpellType.SpeedEnhancement && !immediateCombat)
                .ThenByDescending(spell => groupedSupport && spell.Target is eSpellTarget.GROUP or eSpellTarget.REALM)
                .ThenByDescending(spell => spell.Value)
                .ThenByDescending(spell => spell.Level)
                .ToList();
            // Owner 2026-10-28: a Minstrel keeps the speed song alone, without twisting, while it is on the move, and twists only
            // between one pull and the next: for two minutes after a fight, and not again once it has travelled since (a minute's
            // stop in the middle of a walk is no reason to twist).
            if (traveling)
                _lastSongCombatTick = 0;
            bool betweenPulls = _lastSongCombatTick != 0 && GameLoop.GameLoopTime - _lastSongCombatTick <= TwistBetweenPullsMilliseconds;
            if (!immediateCombat && (traveling || !betweenPulls) && (eCharacterClass)bot.CharacterClass.ID == eCharacterClass.Minstrel &&
                songs.FirstOrDefault(candidate => candidate.SpellType == eSpellType.SpeedEnhancement) is Spell speedSong)
                songs = [speedSong];
            if (onlySpeedSong)
                songs = songs.Where(candidate => candidate.SpellType == eSpellType.SpeedEnhancement).Take(1).ToList();

            if (songs.Count == 0)
            {
                // No currently affordable replacement is not a reason to cancel
                // a still-useful native pulse (nor bypass its own power checks).
                _nextSongTwistTick = GameLoop.GameLoopTime + 4_000;
                return false;
            }

            // The real pulse may have ended from interruption or lack of power.
            // Do not let a stale tracked ID permanently suppress its restart.
            ECSPulseEffect activePulse = Body.effectListComponent.GetPulseEffects()
                .FirstOrDefault(effect => !effect.IsEnding && !effect.IsEnded &&
                    effect.SpellHandler?.Spell is Spell activeSpell && activeSpell.IsPulsing &&
                    !activeSpell.IsHarmful && IsMaintainableClassBuff(activeSpell));
            _activeTwistedSongId = activePulse?.SpellHandler.Spell.ID ?? 0;
            int chosenId = BotSongTwistPolicy.Choose(songs[0].ID, _activeTwistedSongId,
                songs.Select(candidate => new BotSongTwistPolicy.Song(candidate.ID, candidate.CastTime,
                    bot.GetSkillDisabledDuration(candidate), SongRemainingMilliseconds(candidate))).ToArray());
            Spell song = songs.FirstOrDefault(candidate => candidate.ID == chosenId);

            // Preserve the anchor. Only leave after its reuse clears and a real
            // child pulse has enough life for the secondary and return casts.
            if (song == null)
            {
                _nextSongTwistTick = GameLoop.GameLoopTime + 750;
                return false;
            }

            if (song.NeedInstrument && !TryEquipRealInstrument(bot, 0))
            {
                _nextSongTwistTick = GameLoop.GameLoopTime + 5_000;
                return false;
            }

            // Switching away from an instrument ends that song's source, but
            // not its lingering child buffs. Otherwise let the native effect
            // list replace the old source only when the new song actually takes;
            // an asynchronously rejected request must not silence the anchor.
            // Owner 2026-11-06: a performer has one instrument that plays every song (patch 1.97, SpellHandler.CheckInstrument),
            // so a song never needs another one; its pulse ends only when the instrument is no longer in hand.
            if (activePulse?.SpellHandler.Spell is Spell previousSong && previousSong.NeedInstrument &&
                bot.ActiveWeapon?.Object_Type != (int)eObjectType.Instrument)
                activePulse.End();

            GameObject previousTarget = bot.TargetObject;
            GameLiving target = FindMissingMaintenanceTarget(song) ?? bot;
            bot.TargetObject = target;
            bool cast = bot.CastSpell(song, m_mobSpellLine, false);
            bot.TargetObject = previousTarget;
            if (cast)
            {
                _activeTwistedSongId = song.ID;
            }

            // Actual casts, child lifetimes and skill reuse own the timing, not
            // a fixed two-second toggle. No additional timer/service is created.
            _nextSongTwistTick = GameLoop.GameLoopTime + (cast ? 250 : 1_000);
            // Queuing a legal mobile song must not consume the movement turn.
            // Cast selectors still see the pending/active request and cannot
            // enqueue another spell; follow/route decisions may run alongside it.
            return cast && !immediateCombat && !BotSongTwistPolicy.IsMobileSong(bot, song);
        }

        private long SongRemainingMilliseconds(Spell song)
        {
            eEffect type = EffectHelper.GetEffectFromSpell(song);
            IEnumerable<GameLiving> members = song.Target is eSpellTarget.GROUP or eSpellTarget.REALM
                ? Body.Group?.GetMembersInTheGroup() ?? [Body] : [Body];
            return members.Where(member => member.IsAlive && Body.IsWithinRadius(member, Math.Max(350, song.Range)))
                .Select(member => member.effectListComponent.GetSpellEffects(type)
                    .Where(effect => (effect.IsActive || effect.IsStarting) && !effect.IsEnding &&
                        effect.SpellHandler?.Spell.SpellType == song.SpellType)
                    .Select(effect => effect.Duration == 0 ? long.MaxValue : Math.Max(0, effect.ExpireTick - GameLoop.GameLoopTime))
                    .DefaultIfEmpty(0).Max())
                .DefaultIfEmpty(0).Min();
        }

        private void TryMaintainTankChant()
        {
            GameBot bot = BotBody;
            if (bot?.CharacterClass == null ||
                (eCharacterClass)bot.CharacterClass.ID is not (eCharacterClass.Paladin or eCharacterClass.Warden) ||
                !bot.IsAlive || bot.IsOnStableMasterRoute || bot.IsCasting || HasResurrectionDuty() ||
                bot.castingComponent.HasPendingSkillRequests || bot.IsCrowdControlled || bot.IsSilenced ||
                GameLoop.GameLoopTime < _nextSongTwistTick)
                return;

            _nextSongTwistTick = GameLoop.GameLoopTime + 750;
            List<Spell> chants = (bot.MiscSpells ?? []).Concat(bot.InstantMiscSpells ?? [])
                .Where(spell => spell?.Level <= bot.Level && BotSongTwistPolicy.IsManagedSong(bot, spell))
                .GroupBy(spell => spell.SpellType)
                .Select(group => group.OrderByDescending(spell => spell.Level).First()).ToList();
            if (chants.Count == 0) return;
            Spell active = bot.effectListComponent.GetPulseEffects()
                .FirstOrDefault(effect => !effect.IsEnding && !effect.IsEnded &&
                    BotSongTwistPolicy.IsManagedSong(bot, effect.SpellHandler?.Spell))?.SpellHandler.Spell;
            Spell chosen;
            if ((eCharacterClass)bot.CharacterClass.ID == eCharacterClass.Warden)
            {
                bool combat = bot.InCombat || HasAggro || bot.IsAttacking ||
                    bot.Group?.GetMembersInTheGroup().Any(member => member.IsAlive &&
                        member.CurrentRegionID == bot.CurrentRegionID &&
                        bot.IsWithinRadius(member, GROUP_DEFENSE_ASSIST_RADIUS) && member.InCombat) == true;
                bool traveling = bot.IsMoving || bot.IsReturningAfterRelease || bot.Group?.LivingLeader?.IsMoving == true;
                // Owner 2026-11-15: a gamebot Warden out of a fight keeps its speed chant, standing or walking.
                bool keepsSpeed = bot.IsAutonomousWorldBot && !bot.IsPlayerLedGroup && !bot.IsTemporaryGroupHelper && OnlySpeedSongOutOfCombat(combat);
                eSpellType anchor = keepsSpeed ? eSpellType.SpeedEnhancement : BotSongTwistPolicy.WardenAnchor(traveling, combat,
                    bot.Group?.MemberCount > 1, chants.Any(spell => spell.SpellType == eSpellType.Bladeturn));
                // A faster speed in the group (a performer's song) replaces the
                // Warden's travel chant of a companion; it keeps bladeturn or damage add instead.
                Spell speedChant = chants.FirstOrDefault(spell => spell.SpellType == eSpellType.SpeedEnhancement);
                // The Warden's speed is a cast spell, not a chant: while it holds the speed no chant replaces it (the generic upkeep casts it).
                if (anchor == eSpellType.SpeedEnhancement && speedChant == null && (bot.MiscSpells ?? []).Any(spell => spell != null &&
                        spell.SpellType == eSpellType.SpeedEnhancement && spell.IsPulsing && !spell.IsInstantCast && spell.Level <= bot.Level))
                    return;
                if (!keepsSpeed && anchor == eSpellType.SpeedEnhancement && speedChant != null && GroupmateHasStrongerSpeed(speedChant))
                {
                    chants.Remove(speedChant);
                    anchor = eSpellType.Bladeturn;
                }
                chosen = chants.FirstOrDefault(spell => spell.SpellType == anchor) ??
                    chants.FirstOrDefault(spell => spell.SpellType == eSpellType.Bladeturn) ??
                    chants.FirstOrDefault(spell => spell.SpellType == eSpellType.DamageAdd);
                // No PBT round trips: its native recast can exceed child lifetime.
                // Wait for the selected anchor; do not spam/toggle the active one.
            }
            else
            {
                // Owner 2026-11-04: a Paladin's chants are cast in a fixed order in combat (its own when alone, the group's
                // when grouped) and only the endurance chant out of it. See BotChantRotation.
                RotatePaladinChants(bot, chants, active);
                return;
            }

            if (chosen == null || chosen.ID == active?.ID || bot.GetSkillDisabledDuration(chosen) > 0 ||
                bot.Mana < bot.PowerCost(chosen)) return;
            GameObject oldTarget = bot.TargetObject;
            try
            {
                bot.TargetObject = bot;
                bot.CastSpell(chosen, m_mobSpellLine, false);
            }
            finally { bot.TargetObject = oldTarget; }
        }

        private int _paladinChantStep;

        /// <summary>
        /// Owner 2026-11-04: in combat the Paladin casts armor, damage add, combat heal and endurance regen one after the other
        /// (one second apart, four seconds before it starts again); out of combat it holds the endurance chant and nothing
        /// else. Owner 2026-12-11: companions use the same order again, armor chant included; its visual is evaluated in play.
        /// A chant still on its reuse timer is waited for, one it has no power for is skipped, the one already pulsing is not cast again.
        /// </summary>
        private void RotatePaladinChants(GameBot bot, List<Spell> chants, Spell active)
        {
            bool combat = bot.InCombat || HasAggro || bot.IsAttacking || bot.Group?.GetMembersInTheGroup().Any(member =>
                member != bot && member.IsAlive && member.CurrentRegionID == bot.CurrentRegionID &&
                bot.IsWithinRadius(member, GROUP_DEFENSE_ASSIST_RADIUS) && member.InCombat) == true;
            long now = GameLoop.GameLoopTime;

            if (!combat)
            {
                _paladinChantStep = 0;
                Spell endurance = chants.FirstOrDefault(spell => spell.SpellType == eSpellType.EnduranceRegenBuff);
                if (endurance == null || endurance.ID == active?.ID || bot.GetSkillDisabledDuration(endurance) > 0 ||
                    bot.Mana < bot.PowerCost(endurance)) return;
                CastOwnChant(bot, endurance);
                return;
            }

            List<Spell> sequence = BotChantRotation.Order()
                .Select(type => chants.FirstOrDefault(spell => spell.SpellType == type))
                .Where(spell => spell != null).ToList();
            if (sequence.Count == 0) return;
            int step = _paladinChantStep % sequence.Count;
            Spell next = sequence[step];

            if (bot.GetSkillDisabledDuration(next) > 0)
            {
                _nextSongTwistTick = now + BotChantRotation.WaitForReuseMilliseconds;
                return;
            }
            // Already pulsing, or no power for it: it is skipped; a cast that does not take is not repeated at once.
            if (next.ID != active?.ID && bot.Mana >= bot.PowerCost(next))
                CastOwnChant(bot, next);
            _paladinChantStep = BotChantRotation.NextStep(step, sequence.Count);
            _nextSongTwistTick = now + BotChantRotation.DelayAfter(step, sequence.Count);
        }

        private bool CastOwnChant(GameBot bot, Spell chant)
        {
            GameObject previous = bot.TargetObject;
            try
            {
                bot.TargetObject = bot;
                return bot.CastSpell(chant, m_mobSpellLine, false);
            }
            finally { bot.TargetObject = previous; }
        }

        private bool IsUnderImmediateMeleePressure() =>
            AggroList.Keys.Any(attacker => attacker?.IsAlive == true &&
                                           Body.IsWithinRadius(attacker, Body.MeleeAttackRange + 35));

        private void StopTwistedSong()
        {
            if (Body == null)
                return;

            // End the maintained pulse, not the short-duration child buffs it
            // already applied. Scanning also adopts/corrects a song that was
            // started before this brain began tracking its rotation.
            foreach (ECSPulseEffect active in Body.effectListComponent.GetPulseEffects()
                         .Where(effect => effect?.SpellHandler?.Spell is Spell spell &&
                                          spell.IsPulsing && !spell.IsHarmful &&
                                          IsMaintainableClassBuff(spell))
                         .ToList())
            {
                active.End();
            }
            _activeTwistedSongId = 0;
        }

        private static bool IsClassicSongClass(GameBot bot) => bot?.CharacterClass != null &&
            IsClassicSongClass((eCharacterClass)bot.CharacterClass.ID);

        public static bool IsClassicSongClass(eCharacterClass characterClass) => characterClass is
            eCharacterClass.Bard or eCharacterClass.Minstrel or eCharacterClass.Skald;

        /// <summary>
        /// Owner 2026-11-02: "se il leader si sta muovendo, NO BUFF da parte di nessuno (esclusa speed)". True while the
        /// party leader is under way, so every member drops its maintenance buffs until the column halts.
        /// </summary>
        private static bool PartyLeaderIsMoving(GameBot bot)
        {
            GameLiving leader = bot?.Group?.LivingLeader;
            return leader != null && leader != bot && leader is GameNPC npc &&
                   (npc.IsMoving || npc.IsMovingOnPath);
        }

        private GameLiving FindMissingMaintenanceTarget(Spell spell)
        {
            // Its own dexterity first (BotBuffRules): a realm or group dexterity buff goes on the caster before anyone else.
            // A timed group-wide realm buff is cast once for the whole group, so the group claim decides who casts it.
            if (BotBuffRules.IsOwnDexterityBuff(spell) && !LivingHasEffect(Body, spell) && !SpellHandler.IsGroupRealmBuff(spell))
                return Body;

            if (spell.Target is eSpellTarget.PET or eSpellTarget.CONTROLLED)
            {
                GameLiving pet = Body.ControlledBrain?.Body;
                return pet?.IsAlive == true && Body.IsWithinRadius(pet, Math.Max(350, spell.Range)) && !LivingHasEffect(pet, spell)
                    ? pet
                    : null;
            }

            if (spell.Target == eSpellTarget.SELF)
                return LivingHasEffect(Body, spell) ? null : Body;

            if (spell.Target == eSpellTarget.GROUP)
            {
                // A moving native-speed companion only needs to start its own
                // pulse. A group member briefly missing the child effect is
                // not grounds to stop again and restart the three-second cast.
                if (CompanionFollowPolicy.IsNativeCompanionTravelSpeed(BotBody, spell))
                    return LivingHasEffect(Body, spell) ? null : Body;
                // Owner 2026-11-28: a group speed pulse lives on the caster. Recasting it cancels the active pulse
                // (CastingComponent.StartSkill), so a member or pet that has not received a tick must not trigger
                // another cast. Only the caster's group pulse or a stronger one from a nearby groupmate decides;
                // a canceled or replaced one is cast once again. Performer songs keep their own path.
                if (spell.SpellType == eSpellType.SpeedEnhancement && spell.IsPulsing &&
                    !BotSongTwistPolicy.IsManagedSong(Body, spell))
                {
                    Body.ActivePulseSpells.TryGetValue(spell.SpellType, out Spell activePulse);
                    return BotMaintenancePulsePolicy.GroupSpeedPulseIsMaintained(spell, activePulse,
                        GroupmateRunsStrongerGroupSpeed(spell)) ? null : Body;
                }
                IEnumerable<GameLiving> members = Body.Group?.GetMembersInTheGroup() ?? [Body];
                return members.Any(member => member.IsAlive && Body.IsWithinRadius(member, Math.Max(350, spell.Range)) && !LivingHasEffect(member, spell)) ||
                       FindMissingPartyPetBuffTarget(spell) != null
                    ? Body
                    : null;
            }

            if (spell.Target == eSpellTarget.REALM)
            {
                if (!spell.IsPulsing)
                    return SpellHandler.IsGroupRealmBuff(spell)
                        ? FindMissingGroupRealmBuffTarget(spell, 350)
                        : FindRandomMissingRealmBuffTarget(spell, 350);
                if (!LivingHasEffect(Body, spell))
                    return Body;
                return Body.Group?.GetMembersInTheGroup()
                    .FirstOrDefault(member => member != Body && member.IsAlive &&
                                              Body.IsWithinRadius(member, Math.Max(350, spell.Range)) &&
                                              !LivingHasEffect(member, spell)) ?? FindMissingPartyPetBuffTarget(spell);
            }

            return null;
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, BotBuffReservations<GameLiving>> BuffClaims = new();
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Group, BotGroupBuffClaims> GroupBuffClaims = new();

        private GameLiving FindRandomMissingRealmBuffTarget(Spell spell, int minimumRange = 0)
        {
            Group group = Body.Group;
            object scope = group == null ? null : AutonomousRealmRaid.SupportScope(BotBody);
            var claims = scope == null ? null : BuffClaims.GetValue(scope, _ => new());
            int family = (int)EffectHelper.GetEffectFromSpell(spell);
            long now = GameLoop.GameLoopTime;
            int range = Math.Max(minimumRange, spell.CalculateEffectiveRange(Body));
            IEnumerable<GameLiving> members = spell.Target == eSpellTarget.REALM ? AutonomousRealmRaid.SupportMembers(BotBody) : group?.GetMembersInTheGroup() ?? [Body];
            bool Eligible(GameLiving target) => target.IsAlive && Body.IsWithinRadius(target, range) &&
                !LivingHasEffect(target, spell) && !(claims?.IsReserved(target, family, now) ?? false);
            // Owner 2026-11-11: players, companions and world bots first; a pet only when none of them is missing the buff
            // (and never in the upkeep's first pass for a concentration buff, see InPetBuffPasses).
            GameLiving humanoid = BotBuffReservations<GameLiving>.Choose(members, Eligible);
            if (humanoid != null || DefersPetBuffs(spell))
                return humanoid;
            return BotBuffReservations<GameLiving>.Choose(BotGroupPetBuffTargets.Enumerate(BotBody, spell), Eligible);
        }

        /// <summary>
        /// Owner 2026-12-14: a timed realm buff that reaches the whole group is cast without a target on the
        /// bot's own group only (members and their pets in range), like a player; one group claim keeps two
        /// casters of the same group from casting it together.
        /// </summary>
        private GameLiving FindMissingGroupRealmBuffTarget(Spell spell, int minimumRange = 0)
        {
            Group group = Body.Group;
            int family = (int)EffectHelper.GetEffectFromSpell(spell);
            long now = GameLoop.GameLoopTime;
            int range = Math.Max(minimumRange, spell.CalculateEffectiveRange(Body));
            bool Eligible(GameLiving target) => target != null && target.IsAlive &&
                Body.IsWithinRadius(target, range) && !LivingHasEffect(target, spell);
            if (group == null)
                return Eligible(Body) ? Body : null;
            if (GroupBuffClaims.GetValue(group, _ => new()).IsReserved(family, now))
                return null;
            GameLiving humanoid = BotBuffReservations<GameLiving>.Choose(group.GetMembersInTheGroup(), Eligible);
            if (humanoid != null)
                return humanoid;
            return BotBuffReservations<GameLiving>.Choose(
                BotGroupPetBuffTargets.Enumerate(BotBody, spell, ownGroupOnly: true), Eligible);
        }

        private bool CastCoordinatedBuff(Spell spell, bool? queued = null)
        {
            Group group = Body.Group;
            GameLiving target = Body.TargetObject as GameLiving;
            bool groupRealmBuff = !spell.IsPulsing && SpellHandler.IsGroupRealmBuff(spell);
            bool shared = false;
            BotGroupBuffClaims groupClaims = null;
            BotBuffReservations<GameLiving> claims = null;
            int family = 0;
            if (groupRealmBuff)
            {
                if (group != null)
                {
                    groupClaims = GroupBuffClaims.GetValue(group, _ => new());
                    family = (int)EffectHelper.GetEffectFromSpell(spell);
                    if ((target != null && LivingHasEffect(target, spell)) ||
                        !groupClaims.TryReserve(Body, family, GameLoop.GameLoopTime, spell.CastTime))
                        return false;
                }
            }
            else
            {
                shared = group != null && target != null && spell.Target == eSpellTarget.REALM &&
                    !spell.IsPulsing && IsMaintainableClassBuff(spell);
                object sharedScope = shared ? AutonomousRealmRaid.SupportScope(BotBody) : null;
                shared = shared && sharedScope != null; // the group may have been disbanded since the check above
                claims = shared ? BuffClaims.GetValue(sharedScope, _ => new()) : null;
                family = shared ? (int)EffectHelper.GetEffectFromSpell(spell) : 0;
                if (shared && (LivingHasEffect(target, spell) ||
                    !claims.TryReserve(Body, target, family, GameLoop.GameLoopTime, spell.CastTime)))
                    return false;
            }
            bool cast = false;
            GameObject heldTarget = Body.TargetObject;
            try
            {
                if (groupRealmBuff)
                    Body.TargetObject = null;
                cast = queued.HasValue ? Body.CastSpell(spell, m_mobSpellLine, queued.Value) : Body.CastSpell(spell, m_mobSpellLine);
                return cast;
            }
            finally
            {
                if (groupRealmBuff)
                    Body.TargetObject = heldTarget;
                if (!cast)
                {
                    if (groupClaims != null)
                        groupClaims.Release(Body, family);
                    else if (claims != null)
                        claims.Release(Body, target, family);
                }
            }
        }

        private GameLiving FindMissingPartyPetBuffTarget(Spell spell)
        {
            if (DefersPetBuffs(spell))
                return null;
            GameNPC pet = BotGroupPetBuffTargets.Enumerate(BotBody, spell)
                .FirstOrDefault(candidate => !LivingHasEffect(candidate, spell));
            // Native group spells fan out from the caster; realm buffs target one pet.
            return pet == null ? null : spell.Target == eSpellTarget.GROUP ? Body : pet;
        }

        internal static bool TryEquipRealInstrument(GameLiving bot, int requiredInstrument)
        {
            bool CorrectInstrument(DbInventoryItem item) =>
                item?.Object_Type == (int)eObjectType.Instrument &&
                (requiredInstrument <= 0 || item.DPS_AF == requiredInstrument);

            if (CorrectInstrument(bot.ActiveWeapon))
                return true;

            DbInventoryItem distance = bot.Inventory?.GetItem(eInventorySlot.DistanceWeapon);
            if (CorrectInstrument(distance))
            {
                bot.SwitchWeapon(eActiveWeaponSlot.Distance);
                return true;
            }

            DbInventoryItem twoHand = bot.Inventory?.GetItem(eInventorySlot.TwoHandWeapon);
            if (CorrectInstrument(twoHand))
            {
                bot.SwitchWeapon(eActiveWeaponSlot.TwoHanded);
                return true;
            }

            DbInventoryItem packed = bot.Inventory?.AllItems.FirstOrDefault(item =>
                item != null && item.SlotPosition >= (int)eInventorySlot.FirstBackpack &&
                item.SlotPosition <= (int)eInventorySlot.LastBackpack && CorrectInstrument(item));
            if (packed != null && bot.Inventory.MoveItem(
                    (eInventorySlot)packed.SlotPosition,
                    eInventorySlot.TwoHandWeapon,
                    packed.Count))
            {
                bot.SwitchWeapon(eActiveWeaponSlot.TwoHanded);
                return CorrectInstrument(bot.ActiveWeapon);
            }

            return false;
        }

        /// <summary>
        /// The Spiritmaster's one-minute damage shields (Boon of the Fallen and
        /// its ranks). Cast as routine upkeep they ran out before the next fight
        /// and cost the bot a 4-second cast each time, so they are cast only in
        /// combat. Pet focus shields (pulsing) and longer shields are unchanged.
        /// </summary>
        public static bool IsShortCombatShield(Spell spell) =>
            spell?.SpellType == eSpellType.DamageShield && !spell.IsConcentration && !spell.IsPulsing &&
            spell.Target != eSpellTarget.PET && spell.Duration > 0 && spell.Duration <= 60_000;

        /// <summary>
        /// In a fight: shield the pet that is fighting, otherwise the bot itself
        /// when the enemy is attacking it. One cast per expiry, never out of combat.
        /// </summary>
        private bool TryShortCombatShield()
        {
            if (Body.MiscSpells == null || Body.IsCasting || !Body.CanCastMiscSpells || Body.TargetObject is not GameLiving enemy)
                return false;

            Spell shield = Body.MiscSpells
                .Where(spell => IsShortCombatShield(spell) && !AutonomousPetSupport.IsDisabledBotDamageShield(BotBody, spell) &&
                                CanCastDefensiveSpell(spell))
                .OrderByDescending(spell => spell.Level)
                .FirstOrDefault();
            if (shield == null)
                return false;

            GameLiving pet = Body.ControlledBrain?.Body;
            GameLiving target =
                pet != null && pet.IsAlive && pet.InCombat && !LivingHasEffect(pet, shield) &&
                Body.IsWithinRadius(pet, shield.CalculateEffectiveRange(Body)) ? pet :
                Body.InCombat && enemy.TargetObject == Body && !LivingHasEffect(Body, shield) ? Body : null;
            if (target == null)
                return false;

            GameObject oldTarget = Body.TargetObject;
            Body.TargetObject = target;
            bool cast = Body.CastSpell(shield, m_mobSpellLine);
            Body.TargetObject = oldTarget;
            return cast;
        }

        internal static bool IsMaintainableClassBuff(Spell spell) => spell?.SpellType switch
        {
            eSpellType.SpeedEnhancement or
            eSpellType.BodySpiritEnergyBuff or eSpellType.HeatColdMatterBuff or
            eSpellType.SpiritResistBuff or eSpellType.EnergyResistBuff or eSpellType.HeatResistBuff or
            eSpellType.ColdResistBuff or eSpellType.BodyResistBuff or eSpellType.MatterResistBuff or
            eSpellType.AllMagicResistBuff or eSpellType.EnduranceRegenBuff or eSpellType.PowerRegenBuff or
            eSpellType.AblativeArmor or eSpellType.AcuityBuff or eSpellType.AFHitsBuff or
            eSpellType.ArmorAbsorptionBuff or eSpellType.BaseArmorFactorBuff or eSpellType.SpecArmorFactorBuff or
            eSpellType.PaladinArmorFactorBuff or eSpellType.Buff or eSpellType.CelerityBuff or
            eSpellType.ConstitutionBuff or eSpellType.CourageBuff or eSpellType.CrushSlashTrustBuff or
            eSpellType.DexterityBuff or eSpellType.DexterityQuicknessBuff or eSpellType.EffectivenessBuff or
            eSpellType.FatigueConsumptionBuff or eSpellType.FlexibleSkillBuff or eSpellType.HasteBuff or
            eSpellType.HealthRegenBuff or eSpellType.HeroismBuff or eSpellType.MagicResistBuff or
            eSpellType.MeleeDamageBuff or eSpellType.MLABSBuff or eSpellType.ParryBuff or
            eSpellType.PowerHealthEnduranceRegenBuff or eSpellType.StrengthBuff or
            eSpellType.StrengthConstitutionBuff or eSpellType.SuperiorCourageBuff or
            eSpellType.ToHitBuff or eSpellType.WeaponSkillBuff or eSpellType.DamageAdd or
            eSpellType.OffensiveProc or eSpellType.DefensiveProc or eSpellType.DamageShield or
            eSpellType.Bladeturn => true,
            _ => false
        };

        /// <summary>
        /// Another living groupmate provides a faster speed: a bot that knows one
        /// (it will run it), or a real player who is running one right now.
        /// From the stefanrows/OfflineDAoC fork (0.200.0).
        /// </summary>
        private bool GroupmateHasStrongerSpeed(Spell speed)
        {
            Group speedGroup = Body?.Group;
            if (speedGroup == null || speed == null)
                return false;
            foreach (GameLiving member in speedGroup.GetMembersInTheGroup())
            {
                if (member == Body || !member.IsAlive)
                    continue;
                if (member is GamePlayer player)
                {
                    if (player.effectListComponent.GetPulseEffects().Any(effect =>
                            !effect.IsEnding && !effect.IsEnded &&
                            effect.SpellHandler?.Spell is Spell running &&
                            running.SpellType == eSpellType.SpeedEnhancement && running.Value > speed.Value))
                        return true;
                    continue;
                }
                if (member is not GameBot mate)
                    continue;
                if ((mate.MiscSpells ?? []).Concat(mate.InstantMiscSpells ?? [])
                    .Any(spell => spell != null && spell.SpellType == eSpellType.SpeedEnhancement &&
                                  spell.Level <= mate.Level && spell.Value > speed.Value))
                    return true;
            }
            return false;
        }

        /// <summary>Owner 2026-11-28: a nearby groupmate already runs a stronger group speed pulse. A self-only speed
        /// does not count; the caller must not recast its own group speed over it.</summary>
        private bool GroupmateRunsStrongerGroupSpeed(Spell speed)
        {
            Group speedGroup = Body?.Group;
            if (speedGroup == null || speed == null)
                return false;
            int range = Math.Max(350, speed.Range);
            foreach (GameLiving member in speedGroup.GetMembersInTheGroup())
            {
                if (member == Body || !member.IsAlive || member.CurrentRegionID != Body.CurrentRegionID ||
                    !Body.IsWithinRadius(member, range))
                    continue;
                if (member.ActivePulseSpells.TryGetValue(eSpellType.SpeedEnhancement, out Spell active) &&
                    active is { Target: eSpellTarget.GROUP, IsPulsing: true } &&
                    active.Value > speed.Value)
                    return true;
            }
            return false;
        }

        private eAutonomousThinkMode CurrentThinkMode() => HasAggro || Body?.InCombat == true
                ? eAutonomousThinkMode.Combat
                : BotBody?.IsPlayerLedGroup == true
                    ? eAutonomousThinkMode.PlayerLed
                    : BotBody?.IsRecoveryResting == true
                        ? eAutonomousThinkMode.Resting
                        : Body?.IsMoving == true || AutonomousGroupMotion.GroupTraveling(BotBody)
                            ? eAutonomousThinkMode.Travel
                            : eAutonomousThinkMode.Planning;

        private eAutonomousFidelity CurrentFidelity()
        {
            if (BotBody?.IsPlayerLedGroup == true)
                return eAutonomousFidelity.NearbyHuman;

            long now = GameLoop.GameLoopTime;
            if (now < _nextFidelityCheckTick)
                return _cachedFidelity;
            _nextFidelityCheckTick = now + 5_000 + (Body?.ObjectID ?? 0) % 1_500;
            if (Body?.IsVisibleToPlayers != true)
                return _cachedFidelity = eAutonomousFidelity.Efficient;
            return _cachedFidelity = Body.GetPlayersInRadius(6000).Count > 0
                ? eAutonomousFidelity.NearbyHuman
                : eAutonomousFidelity.Standard;
        }

        public override void KillFSM()
        {
            FSM.KillFSM();
        }

        public override void Notify(DOLEvent e, object sender, EventArgs args)
        {
            if (e == GameLivingEvent.AttackedByEnemy && args is AttackedByEnemyEventArgs attackArgs)
            {
                OnAttackedByEnemy(attackArgs.AttackData);
            }
        }

        #endregion

        #region FSM States

        private class BotState : FSMState
        {
            protected BotBrain _brain;

            public BotState(BotBrain brain) : base()
            {
                _brain = brain;
            }

            public override void Enter() { }
            public override void Exit() { }
            public override void Think() { }
        }

        private class BotState_Idle : BotState
        {
            public BotState_Idle(BotBrain brain) : base(brain)
            {
                StateType = eFSMStateType.IDLE;
            }

            public override void Enter()
            {
                if (_brain.Body != null)
                {
                    _brain.Body.StopFollowing();
                    _brain.Body.StopAttack();
                }
            }

            public override void Think()
            {
                using var _section = NavQueryProfile.Section("State.Idle");
                _brain.AlreadyCheckedHeals = false;

                if (_brain.HasAggro)
                {
                    _brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
                    return;
                }

                GamePlayer leader = _brain.AssistedPlayer;
                if (leader != null && leader.IsAlive)
                {
                    // Check if owner is attacking something
                    if (leader.TargetObject is GameLiving ownerTarget
                        && !BotPartyRoles.IsSupport(_brain.BotBody)
                        && PlayerLedPullCoordinator.Available(_brain.BotBody, leader)
                        && _brain.Body.IsWithinRadius(ownerTarget, GROUP_DEFENSE_ASSIST_RADIUS)
                        && (leader.IsAttacking || (leader.IsCasting && leader.castingComponent?.SpellHandler?.Spell?.IsHarmful == true))
                        && _brain.CanAggroTarget(ownerTarget))
                    {
                        _brain.AddToAggroList(ownerTarget, 1);
                        _brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
                        return;
                    }

                    if (!_brain.Body.IsWithinRadius(leader, 650))
                    {
                        _brain.FSM.SetCurrentState(eFSMStateType.FOLLOW);
                        return;
                    }
                }

                if (!_brain.CheckSpells(eCheckSpellType.Defensive))
                    _brain.TopUpQuietParty();
            }
        }

        private class BotState_Follow : BotState
        {
            public BotState_Follow(BotBrain brain) : base(brain)
            {
                StateType = eFSMStateType.FOLLOW;
            }

            public override void Enter()
            {
                _brain.FollowFormation();
            }

            public override void Think()
            {
                using var _section = NavQueryProfile.Section("State.Follow");
                _brain.AlreadyCheckedHeals = false;

                if (_brain.HasAggro)
                {
                    _brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
                    return;
                }

                // Persistent world bots have no human leader. Their release walk
                // must run before the ordinary owner/leader guard or they would
                // enter IDLE immediately and remain stranded at the bind point.
                if (_brain.BotBody.ContinueReturnJourney())
                    return;

                GamePlayer leader = _brain.AssistedPlayer;
                if (leader == null || !leader.IsAlive)
                {
                    _brain.FSM.SetCurrentState(eFSMStateType.IDLE);
                    return;
                }

                // Check if owner is in combat or attacking something
                if (leader.IsAttacking || (leader.IsCasting && leader.castingComponent?.SpellHandler?.Spell?.IsHarmful == true))
                {
                    // Try to get owner's target
                    if (leader.TargetObject is GameLiving ownerTarget
                        && !BotPartyRoles.IsSupport(_brain.BotBody)
                        && PlayerLedPullCoordinator.Available(_brain.BotBody, leader)
                        && _brain.Body.IsWithinRadius(ownerTarget, GROUP_DEFENSE_ASSIST_RADIUS)
                        && ownerTarget.IsAlive
                        && _brain.CanAggroTarget(ownerTarget))
                    {
                        _brain.AddToAggroList(ownerTarget, 1);
                        _brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
                        return;
                    }

                    // If owner is in combat but we don't have a valid target, check recent attackers
                }

                // No combat — heal/buff
                if (_brain.CheckHeals())
                {
                    _brain.FollowDuringMobileSong();
                    return;
                }

                // A native caster-speed pulse is not a mobile performer song.
                // Keep the temporary companion planted for the real cast; the
                // next FOLLOW pulse resumes formation as soon as it finishes.
                if (CompanionFollowPolicy.NativeTravelSpeedCastInProgress(_brain.BotBody))
                    return;

                // Temporary companions already passed through the strict rest
                // preflight before songs, buffs, pets, roleplay, and this FSM.
                // Keep the autonomous threshold policy byte-for-byte scoped to
                // non-temporary playerbots until companion behavior is proven.
                if (!_brain.BotBody.IsTemporaryGroupHelper)
                {
                    bool rest = AutonomousRestPolicy.ShouldRest(
                        leader.CurrentRegionID == _brain.Body.CurrentRegionID &&
                            _brain.Body.IsWithinRadius(leader, 350),
                        AutonomousRestPolicy.MovementBlocksRest(
                            _brain.Body.IsMoving,
                            leader.IsMoving,
                            _brain._ambientWanderMovement),
                        BotRestRecovery.BlocksRest(_brain.BotBody),
                        _brain.BotBody.IsRecoveryResting,
                        _brain.Body.HealthPercent,
                        _brain.Body.ManaPercent,
                        _brain.Body.EndurancePercent,
                        _brain.Body.MaxMana > 0);
                    if (rest)
                        _brain._ambientWanderMovement = false;
                    if (rest)
                        _brain.BotBody.BeginRecoveryRest();
                    else
                        _brain.BotBody.WakeRecoveryRest();
                    if (rest)
                        return;
                }

                // Ambient movement is deliberately the lowest priority. Healing,
                // pet maintenance, resting and defensive abilities all finish first.
                if (!_brain.Body.InCombat && _brain.CheckSpells(eCheckSpellType.Defensive))
                {
                    _brain.FollowDuringMobileSong();
                    return;
                }

                // Idle bots stand in formation; there is no idle wandering (it walked
                // at 40% speed). Bot chat is disabled at the source.
                _brain.FollowFormation();
                // Owner 2026-11-29: a companion standing with a quiet party tops up
                // the members below 99% too; the follow state had only the normal heals.
                if (_brain.TopUpQuietParty())
                    return;
            }

            public override void Exit()
            {
                _brain.Body.StopFollowing();
            }
        }

        private class BotState_Aggro : BotState
        {
            private const int LEAVE_WHEN_OUT_OF_COMBAT_FOR = 6000;
            private long _aggroEndTime;

            public BotState_Aggro(BotBrain brain) : base(brain)
            {
                StateType = eFSMStateType.AGGRO;
            }

            public override void Enter()
            {
                _brain._ambientWanderMovement = false;
                // The first-contact window starts at the state's first think, not when it was set:
                // a pull or raid call ordered between thinks (travel/planning intervals reach ~10 s)
                // otherwise expired before the bot ever acted on it (run 9/10 pull loops, raid
                // target calls that never landed on Summoner Cunovinda).
                _aggroEndTime = long.MaxValue;
            }

            public override void Exit()
            {
                _brain.Body.StopAttack();
                _brain.Body.TargetObject = null;
                _brain.ClearAggroList();
                // Owner 2026-11-20: when the fight is over a support healer leaves its station at once, so the formation walk of the Follow state is
                // the only order it has (a walk to the station still on its way kept it out of the formation).
                _brain.StopWalkingToStation();
            }

            public override void Think()
            {
                using var _section = NavQueryProfile.Section("State.Aggro");
                _brain.AlreadyCheckedHeals = false;
                if (_aggroEndTime == long.MaxValue)
                    _aggroEndTime = GameLoop.GameLoopTime + LEAVE_WHEN_OUT_OF_COMBAT_FOR;

                if (_brain._returnToFormationAfterPull && _brain.ActiveOrderedPullTarget == null &&
                    _brain.CalculateNextAttackTarget() == null)
                {
                    _brain._returnToFormationAfterPull = false;
                    if (_brain.Body.IsCasting)
                        _brain.Body.StopCurrentSpellcast();
                    _brain.Body.StopAttack();
                    _brain.Body.TargetObject = null;
                    _brain.ClearAggroList();
                    _brain.FSM.SetCurrentState(_brain.AssistedPlayer?.IsAlive == true
                        ? eFSMStateType.FOLLOW
                        : eFSMStateType.IDLE);
                    return;
                }

                if (_brain.ActiveOrderedPullTarget == null &&
                    (!_brain.HasAggro || (!_brain.HasCommittedDungeonPull &&
                        !_brain.Body.InCombatInLast(LEAVE_WHEN_OUT_OF_COMBAT_FOR) && GameServiceUtils.ShouldTick(_aggroEndTime))))
                {
                    if (!_brain.Body.IsMezzed && !_brain.Body.IsStunned)
                    {
                        if (_brain.AssistedPlayer != null && _brain.AssistedPlayer.IsAlive)
                            _brain.FSM.SetCurrentState(eFSMStateType.FOLLOW);
                        else
                            _brain.FSM.SetCurrentState(eFSMStateType.IDLE);

                        return;
                    }
                }

                // Passive stance: heals only, no attacking
                if (_brain.BotBody.Stance == eBotStance.Passive)
                {
                    _brain.CheckHeals();
                    return;
                }

                // Owner 2026-12-15: a caster or healer fighting an epic boss plays by the boss fight module first (BossFightTactics).
                if (_brain.TryBossFightTurn())
                    return;
                // Owner 2026-12-18: a caster or healer in RvR escapes an enemy on it in melee (RvR fight module, bots/rvrfight).
                if (_brain.TryRvrFightTurn())
                    return;
                // Owner 2026-12-18: a melee attacker in RvR steps behind or beside an enemy fighting someone else (bots/rvrfight);
                // owner 2026-12-19: a bot or companion does the same round a monster, epic bosses and dragons included.
                if (_brain.TryRvrFlankTurn())
                    return;

                if (_brain.HoldsExclusiveSupportRole())
                {
                    _brain.PerformGroupSupport();
                }
                else if (_brain.IsHealer)
                {
                    if (!_brain.CheckHeals())
                        _brain.AttackMostWanted();
                }
                else
                    _brain.AttackMostWanted();
            }
        }

        private class BotState_Passive : BotState
        {
            public BotState_Passive(BotBrain brain) : base(brain)
            {
                StateType = eFSMStateType.PASSIVE;
            }

            public override void Enter()
            {
                _brain.Body.StopAttack();
                _brain.Body.StopFollowing();
                _brain.ClearAggroList();
            }

            public override void Think()
            {
                _brain.AlreadyCheckedHeals = false;

                if (_brain.IsHealer)
                    _brain.CheckHeals();
            }
        }

        #endregion

        #region Combat

        public virtual void AttackMostWanted()
        {
            if (!IsActive)
                return;

            // A bot's first move of a new fight waits a moment, unless it has already acted (cast or swing).
            if (!_reactionFightStarted)
            {
                _reactionFightStarted = true;
                if (Body != null && !Body.IsCasting && Body.attackComponent?.AttackState != true)
                    _engageReadyAt = GameLoop.GameLoopTime + BotReactionDelay.Next(BotReactionDelay.Engage);
            }
            if (BotReactionDelay.StillReacting(GameLoop.GameLoopTime, _engageReadyAt))
                return;

            if (AutonomousDefensivePull.Hold(BotBody))
            {
                if (!Body.IsCasting) CheckHeals();
                return;
            }

            EnforceCompanionEngagementRange();

            if (HoldsExclusiveSupportRole())
            {
                PerformGroupSupport();
                return;
            }

            // A pet focus shield channel stands still; heals and add control may take over it.
            if (WatchPetFocusShield())
            {
                ContinuePetFocusShield();
                return;
            }

            // The native handler owns an accepted cast through completion (and
            // handles real hits, range/LOS loss and death). Do not replace it
            // with a melee/range/pull decision merely because an enemy is near.
            // This also preserves legal uninterruptible casts.
            if (Body.IsCasting &&
                !SavageBotCombatPolicy.MayAttackDuringActiveCast(
                    (eCharacterClass)BotBody.CharacterClass.ID,
                    Body.castingComponent?.SpellHandler?.Spell))
                return;

            GameLiving protectionTarget = FindProtectionTarget();
            if (protectionTarget != null)
                AddToAggroList(protectionTarget, 10000);

            GameLiving directAttacker = RecentDirectAttacker();

            // Owner 2026-11-26: a solo Hunter ambusher opens with the bow without its pet. The pet comes back at once when an
            // enemy is on it in melee, otherwise as soon as the first arrow has left the bow. The summon is instant, so the
            // current draw is not interrupted.
            if (AutonomousAmbushStealth.MaySummonPetNow(BotBody, directAttacker) &&
                AutonomousPetSupport.SummonMissingMainPet(BotBody, ref _nextDeployablePetTick))
                return;

            // Bow release is driven by AttackAction, not by this brain pulse.
            // Re-entering the general target/movement decision while Aim is
            // pending is what produced the rapid draw animation with no arrow.
            // A close attacker or a group-protection emergency still breaks the
            // guard and follows the existing defensive/melee behavior.
            // A stalled close-range draw (see RequestArcherMeleeFallback) no
            // longer owns the turn, so the melee fallback below can engage.
            if (!ArcherMeleeFallbackActive && Body.TargetObject is GameLiving currentBowTarget &&
                BotRangedCombat.BowDrawOwnsDecision(
                    (eCharacterClass)BotBody.CharacterClass.ID,
                    Body.attackComponent?.AttackState == true,
                    Body.ActiveWeaponSlot,
                    currentBowTarget.IsAlive && currentBowTarget.ObjectState == GameObject.eObjectState.Active &&
                    (currentBowTarget is not DOL.GS.Keeps.GuardLord || Body.IsWithinRadius(currentBowTarget, 280)),
                    Body.attackComponent != null && Body.IsWithinRadius(currentBowTarget, Body.attackComponent.AttackRange),
                    directAttacker != null && Body.IsWithinRadius(directAttacker, Body.MeleeAttackRange + 200),
                    protectionTarget != null))
                return;

            GameObject previousAttackTarget = Body.TargetObject;
            // Owner 2026-11-11: the companion ordered to assist its leader's attack on an enemy character stays on that target,
            // over its own aggro list, its stickiness, whoever attacks it and group protection (CompanionEngagementMode.ForceAssist).
            // Owner 2026-11-16: one forced target for every case that forces one: the companion's assist order, or the target this
            // bot itself was told to take (ForceTarget, for instance the healer of a target nobody can wear down).
            // Owner 2026-11-25: an explicit player order wins over the pet rule too: a forced pet remains the target.
            GameLiving forcedTarget = CompanionEngagementMode.ForcedAssistTarget(Body) ?? CurrentForcedTarget();
            if (forcedTarget != null && !AggroList.ContainsKey(forcedTarget))
                AddToAggroList(forcedTarget, Math.Max(100, forcedTarget.EffectiveLevel * 10));
            GameLiving activePetTarget = BotBody?.IsAutonomousWorldBot == true && !BotBody.IsPlayerLedGroup
                ? AutonomousPetSupport.ActiveOwnedPetCombatTarget(BotBody)
                : null;
            if (activePetTarget != null)
                AddToAggroList(activePetTarget, Math.Max(1, activePetTarget.EffectiveLevel));
            // The pet's fight is not followed onto a mesmerized or rooted monster (BotBrain.CrowdControlRespect).
            if (activePetTarget != null && IsBreakablyControlled(activePetTarget))
                activePetTarget = null;
            // Once our own pet has made contact, keep the owner and pet on that
            // same live opponent unless the owner is personally attacked or is
            // protecting a group member. Generic aggro may still contain the
            // previous pull and used to make archers/casters repeatedly switch
            // away from the fight their pet had already started.
            // Owner 2026-11-25: a pet on a healer of the group is the one pet a member may take, and only to stun it (MeleePetToControl
            // returns it for a few seconds); every other pet is ignored in favour of any player or bot (rule 1).
            GameLiving meleePet = MeleePetToControl();
            // Owner 2026-12-17: an RvR tank with nobody to protect assists its group's attackers (RvR fight module, bots/rvrfight).
            // Owner 2026-12-18: companions too ("vorrei che i companion si comportassero come i bot"); a player's order
            // (forcedTarget: forced assist, /engage) still comes first.
            GameLiving rvrAssist = forcedTarget == null && protectionTarget == null && UsesRvrTankRules ? FindRvrAssistTarget() : null;
            // Like the pet's target above: in the aggro list, so the aggro state and the brief target hold keep it.
            if (rvrAssist != null)
                AddToAggroList(rvrAssist, Math.Max(1, rvrAssist.EffectiveLevel));
            GameLiving picked = forcedTarget ?? protectionTarget ?? rvrAssist ?? directAttacker ?? meleePet ?? activePetTarget ?? CalculateCompanionTarget();
            // The explicit order of a player is the only exception to the pet rule, so a forced target is never swapped; the pet being
            // stunned is kept even when a player is near, or the stun would never land.
            if (forcedTarget == null && picked != meleePet)
                picked = PreferPlayerOverPet(picked);
            // Owner 2026-12-18 ("non abbandonare un bersaglio che sta per morire"): a dying enemy is finished first, over the
            // assist, the kill order and a new attacker; a player's order (forced assist, or the pull, /engage or assist order a
            // companion is carrying out: ActiveOrderedPullTarget), group protection and the pet on a healer still win.
            if (forcedTarget == null && protectionTarget == null && (meleePet == null || picked != meleePet) &&
                (ActiveOrderedPullTarget is not { } ordered || picked != ordered) &&
                KeepDyingTarget(previousAttackTarget, picked) is { } dying)
                picked = dying;
            Body.TargetObject = HoldTargetBriefly(previousAttackTarget, picked,
                forcedTarget == null && (protectionTarget != null || picked == meleePet));
            RedirectPetFromControlledTarget(Body.TargetObject as GameLiving);
            MaintainTankPeel();
            // A tethered boss outside its tether is immune: stop hitting it and lead it home (AutonomousTetherReset).
            if (Body.TargetObject is GameNPC tetheredBoss && AutonomousTetherReset.TryHandle(BotBody, tetheredBoss))
                return;

            if (Body.TargetObject != null)
            {
                if (BotBody.IsAutonomousWorldBot && Body.TargetObject is DOL.GS.Keeps.GuardLord lord &&
                    !Body.IsWithinRadius(lord, 280))
                {
                    Body.StopAttack();
                    Body.PathTo(new Point3D(lord.X, lord.Y, lord.Z), Body.MaxSpeed);
                    return;
                }
                if (Body.TargetObject is GameLiving ambushTarget && TryApproachAmbush(ambushTarget))
                    return;
                // Owner 2026-12-15: a stationary hidden bot faces its target before the positional opener check; TurnTo
                // changes the heading at once, so CanUseStyle sees the right direction in this same turn.
                if (Body.IsStealthed && !Body.IsMoving && Body.TargetObject is GameLiving turnTarget)
                    Body.TurnTo(turnTarget);
                // Owner 2026-12-15: an autonomous stealth opener (assassin style or archer Critical Shot) stays hidden
                // for the opening blow; ordinary attacks still leave stealth before the swing.
                bool stealthOpenerQueued = BotBody != null && Body.TargetObject is GameLiving openerTarget &&
                    BotMeleeStylePolicy.TryQueueStealthOpener(BotBody, openerTarget, Body.attackComponent?.attackAction?.LastAttackData);
                bool criticalShotAttempt = !stealthOpenerQueued && BotBody != null &&
                    Body.TargetObject is GameLiving shotTarget &&
                    BotStealthOpeners.CanAttemptCriticalShot(BotBody, shotTarget, Body.Endurance);
                bool criticalShotInProgress = CriticalShotInProgress;
                if (Body.IsStealthed && !stealthOpenerQueued && !criticalShotAttempt && !criticalShotInProgress)
                    Body.Stealth(false);

                if (Body.TargetObject is GameLiving pullTarget && pullTarget == ActiveOrderedPullTarget &&
                    ApproachPlayerLedPullTarget(pullTarget))
                    return;

                // Owner 2026-10-31: a spell caster never casts at a keep door; it walks up and hits it with its staff
                // (companions /spawn included, whatever their no-staff rule: that rule is for monsters and players).
                // Owner 2026-12-16: companions never use harmful magic on any door (GameKeepDoor or GameDoor).
                bool keepsBardSong = BardKeepsCombatSong(IsBard(), BotBody?.Group?.MemberCount > 1);
                bool casterAtDoor = CasterHitsDoorWithStaff(PrefersCurrentSpellRange(), Body.TargetObject is DOL.GS.Keeps.GameKeepDoor) ||
                    CompanionDoorPolicy.NeverCastsMagicAtDoor(Body, Body.TargetObject);
                bool rangedCaster = PrefersCurrentSpellRange() && !casterAtDoor;

                // A melee bot already chasing its own target at stick range keeps
                // that order. Clearing it every think made NpcStartAttack stop the
                // running bot and re-follow, which clients saw as rubberbanding.
                // A caster meleeing because it is out of power chases like a melee bot.
                bool outOfPowerMelee = rangedCaster && AllowsCasterStaffMelee && !keepsBardSong && OutOfPowerForOffense();
                if (rangedCaster && !outOfPowerMelee || !IsMeleeChasing(Body.TargetObject))
                    Body.StopFollowing();
                if (!rangedCaster && Body.TargetObject is GameLiving meleeTarget && TryEngageUnderMeleePressure(meleeTarget))
                    return;

                // End our own staff swings/chase before considering a spell.
                // Otherwise each new swing refreshes SelfInterruptTime forever.
                // Actual incoming interruption still goes through native rules.
                // A caster with no power for any attack spell keeps swinging.
                // A /spawn caster never swings at all (AllowsCasterStaffMelee).
                if (rangedCaster && Body.attackComponent.AttackState &&
                    (!AllowsCasterStaffMelee || !Body.IsBeingInterruptedByOther && !OutOfPowerForOffense()))
                    Body.StopAttack();

                if (!UsesDefensiveOnlyPet)
                {
                    // Primary caster-pet classes never hand ownership of the AI
                    // turn to the pet. The pet gets the same target while the
                    // owner continues immediately through its ordinary legal
                    // spell/range/melee decision below.
                    if (BotBody.CharacterClass != null &&
                        AutonomousPetSupport.UsesIndependentOwnerPetCombat((eCharacterClass)BotBody.CharacterClass.ID))
                        AutonomousPetSupport.SynchronizeIndependentPet(
                            Body,
                            Body.ControlledBrain,
                            ResolvePetCombatTarget(Body.TargetObject as GameLiving));
                    else
                        CommandPetAttack(Body.TargetObject as GameLiving);
                }

                if (protectionTarget != null && TryPriorityTaunt(protectionTarget))
                {
                    Body.StopAttack();
                    return;
                }

                // A /spawn caster lets the tank build threat after a /pull or
                // /grind pull: its pet already has its order above, the caster
                // only closes to spell range until the hold ends or it is hit.
                if (PullOffenseHeld)
                {
                    Body.StopAttack();
                    if (Body.TargetObject is GameLiving heldTarget)
                        ApproachForOffensiveSpell(heldTarget);
                    return;
                }

                bool bowCycleOwnsAction = Body.attackComponent != null &&
                    Body.rangeAttackComponent != null &&
                    BotRangedCombat.BowCycleOwnsAction(
                        (eCharacterClass)BotBody.CharacterClass.ID,
                        Body.attackComponent.AttackState,
                        Body.ActiveWeaponSlot,
                        Body.rangeAttackComponent.RangedAttackState);
                bool spellAction = !bowCycleOwnsAction && !casterAtDoor && CheckSpells(eCheckSpellType.Offensive);
                bool hasPendingSpell = Body.castingComponent?.HasPendingSkillRequests == true;
                Spell pendingSpell = null;
                if (hasPendingSpell)
                    Body.castingComponent.TryPeekPendingSpell(out pendingSpell);
                bool continueSavageMelee = SavageBotCombatPolicy.ContinueMeleeAfterSpell(
                    (eCharacterClass)BotBody.CharacterClass.ID,
                    spellAction,
                    Body.IsCasting,
                    Body.castingComponent?.SpellHandler?.Spell,
                    hasPendingSpell,
                    pendingSpell);
                bool preserveRangedDraw = BotRangedCombat.PreserveDrawAfterInstantSpell(
                    spellAction,
                    Body.IsCasting,
                    Body.castingComponent?.HasPendingSkillRequests == true,
                    Body.ActiveWeaponSlot,
                    Body.rangeAttackComponent?.RangedAttackState ?? eRangedAttackState.None);
                bool continueMinstrelMelee = MinstrelBotCombatPolicy.ContinueAfterInstantDamage(
                    UsesMinstrelHybridCombat, spellAction, Body.IsCasting,
                    Body.castingComponent?.SpellHandler?.Spell, hasPendingSpell, pendingSpell);
                if (spellAction && !continueSavageMelee && !preserveRangedDraw && !continueMinstrelMelee)
                {
                    Body.StopAttack();
                }
                else
                {
                    if (rangedCaster && Body.TargetObject is GameLiving spellTarget)
                    {
                        // Try casts (including instant spells) first.
                        // A close incoming attack permits melee, and so does
                        // having no power for any attack spell: the caster walks
                        // in with its staff until it can cast again. Cooldowns,
                        // an already-active debuff or a rejected cast never
                        // order a staff charge. /spawn casters skip both melee
                        // fallbacks and keep to their spells at range. A grouped
                        // Bard also skips them: the endurance regeneration song
                        // must stay up for the whole fight.
                        if (!keepsBardSong && AllowsCasterStaffMelee && TryEngageUnderMeleePressure(spellTarget)) return;
                        if (!keepsBardSong && AllowsCasterStaffMelee && TryOutOfPowerMelee(spellTarget)) return;
                        ApproachForOffensiveSpell(spellTarget);
                        return;
                    }

                    CheckOffensiveAbilities();

                    if (Body.ControlledBrain != null && !UsesDefensiveOnlyPet)
                        CommandPetAttack(Body.TargetObject as GameLiving);

                    if (BotBody.CharacterClass.ClassType == eClassType.ListCaster && BotBody.CharacterClass.ID != (int)eCharacterClass.Valewalker)
                    {
                        if (!casterAtDoor && Body.TargetObject is GameLiving casterTarget && ApproachForOffensiveSpell(casterTarget))
                            return;

                    }

                    // Switch weapon based on stance and target distance before attacking
                    if (Body.TargetObject is GameLiving livingTarget)
                    {
                        int distance = (int)Body.GetDistanceTo(livingTarget);
                        var stance = BotBody.Stance;
                        DbInventoryItem distanceItem = BotBody.Inventory.GetItem(eInventorySlot.DistanceWeapon);
                        bool hasRangedCombatWeapon = BotRangedCombat.CanUse(BotBody, distanceItem) &&
                                                     Body.Endurance >= Body.rangeAttackComponent.ShotEnduranceCost;

                        // Direct melee pressure was handled above by
                        // TryEngageUnderMeleePressure.  Until that happens, a
                        // persistent Scout/Hunter/Ranger holds bow range even
                        // when its target closes inside nominal melee distance.
                        // Proximity alone must not restart a valid draw.
                        bool targetForcesMelee = distance <= Body.MeleeAttackRange &&
                                                 !BotRangedCombat.UsesAutonomousBowPositioning(BotBody) ||
                                                 ArcherMeleeFallbackActive;

                        bool useRanged = BotRangedCombat.ShouldUseRangedWeapon(
                            (eCharacterClass)BotBody.CharacterClass.ID,
                            stance,
                            targetForcesMelee,
                            hasRangedCombatWeapon);
                        if (useRanged)
                        {
                            if (Body.ActiveWeaponSlot != eActiveWeaponSlot.Distance)
                                Body.SwitchWeapon(eActiveWeaponSlot.Distance);

                            int rangedAttackRange = Body.attackComponent.AttackRange;
                            if (BotRangedCombat.ShouldCloseToRangedRange(
                                    true, distance, rangedAttackRange))
                            {
                                int desired = BotRangedCombat.BowApproachDistance(Body.MeleeAttackRange, rangedAttackRange);
                                BotBody.WakeRecoveryRest();   // a resting bot ignores follow orders
                                Body.StopAttack();
                                Body.Follow(livingTarget,
                                    (short)Math.Clamp(desired, 160, short.MaxValue),
                                    (short)Math.Clamp((int)MAX_AGGRO_LIST_DISTANCE, 200, (int)short.MaxValue));
                                return;
                            }
                        }
                        else
                        {
                            // Includes the class-level Savage override. A real
                            // melee weapon makes StartAttack close to the target
                            // instead of entering the ranged draw state. Repair
                            // the GameBot loadout once before conceding that the
                            // actor has no legal melee action; never leave a
                            // stale "Fighting" target with no weapon.
                            bool weaponReady = SwitchToUsableMeleeWeapon();
                            if (!weaponReady)
                            {
                                BotBody.EnsureBotWeaponReady();
                                weaponReady = SwitchToUsableMeleeWeapon();
                            }
                            if (!weaponReady)
                            {
                                Body.StopAttack();
                                Body.TargetObject = null;
                                return;
                            }
                            QueueUsableMeleeStyle();
                        }
                    }

                    bool criticalShot = Body.ActiveWeaponSlot == eActiveWeaponSlot.Distance &&
                        Body.TargetObject is GameLiving criticalTarget &&
                        BotStealthOpeners.CanAttemptCriticalShot(BotBody, criticalTarget, Body.Endurance);
                    if (criticalShot)
                        Body.rangeAttackComponent.RangedAttackType = eRangedAttackType.Critical;
                    if (Body.IsStealthed && !criticalShot && !CriticalShotInProgress &&
                        !BotMeleeStylePolicy.HasQueuedStealthOpener(BotBody))
                        Body.Stealth(false);

                    // Preserve a draw already in progress. Melee keeps its
                    // existing follow/retry behavior; a new target still starts.
                    if (Body.ActiveWeaponSlot != eActiveWeaponSlot.Distance ||
                        BotRangedCombat.NeedsAttackStart(Body.attackComponent.AttackState, previousAttackTarget, Body.TargetObject))
                        Body.StartAttack(Body.TargetObject);
                }
            }
            else
            {
                TryEnterStealthWhileIdle();
            }
        }

        private void TryEnterStealthWhileIdle()
        {
            // Idle is not a reason to hide (and slow travel). Stealth belongs to
            // the approach to a legal enemy player/bot, not random PvE pauses,
            // or to a companion hidden with its hidden player (CompanionStealth).
            // A stealth class on its own inside an ambush rectangle stays hidden (owner 2026-11-25, AutonomousAmbushStealth).
            if (Body.IsStealthed && !CompanionStealth.HoldsStealth(BotBody) && !AutonomousAmbushStealth.Holds(BotBody)) Body.Stealth(false);
        }

        private bool CriticalShotInProgress =>
            Body?.rangeAttackComponent is { } ranged &&
            BotStealthOpeners.CriticalShotInProgress(ranged.RangedAttackType, ranged.RangedAttackState);

        private long _nextStealthOpenerMoveTick;
        private bool _hasStealthOpenerPoint;
        private Vector3 _stealthOpenerPoint;
        private GameLiving _stealthOpenerTarget;
        private GameLiving _stealthOpenerDoneFor;
        private long _stealthOpenerAttemptUntil;

        private void ResetStealthOpenerAttempt(bool clearDone = false)
        {
            _stealthOpenerTarget = null;
            _stealthOpenerAttemptUntil = 0;
            _stealthOpenerPoint = default;
            _hasStealthOpenerPoint = false;
            _nextStealthOpenerMoveTick = 0;
            if (clearDone)
                _stealthOpenerDoneFor = null;
        }

        /// <summary>
        /// Owner 2026-12-15: a hidden autonomous assassin may take a short step inside the native arc of its opener (Perforate Artery
        /// in the front half, Backstab II/I in the rear half). It never crosses to the other half or circles the target: after
        /// <see cref="BotStealthOpeners.PositionAttemptMilliseconds"/> it gives up and attacks with the anytime style.
        /// </summary>
        private bool TryStealthOpenerPositioning(GameLiving target)
        {
            if (target == null || BotBody == null || !BotStealthOpeners.MayOpen(BotBody, target))
            {
                ResetStealthOpenerAttempt(clearDone: BotBody?.IsStealthed != true);
                return false;
            }
            if (_stealthOpenerDoneFor != null && _stealthOpenerDoneFor != target)
                _stealthOpenerDoneFor = null;
            if (_stealthOpenerDoneFor == target)
                return false;
            Style opener = BotStealthOpeners.OpenerStyle(BotBody, target);
            if (opener == null || !BotMeleeStylePolicy.OpenerUsable(BotBody, opener))
            {
                ResetStealthOpenerAttempt();
                return false;
            }
            long now = GameLoop.GameLoopTime;
            AttackData lastAttack = Body.attackComponent?.attackAction?.LastAttackData;
            if (!Body.IsMoving)
                Body.TurnTo(target);
            if (StyleProcessor.CanUseStyle(lastAttack, BotBody, opener, BotMeleeStylePolicy.Weapon(BotBody, opener)))
            {
                ResetStealthOpenerAttempt();
                return false;
            }
            if (_stealthOpenerTarget != target)
            {
                if (_stealthOpenerTarget != null)
                    ResetStealthOpenerAttempt();
                _stealthOpenerTarget = target;
                _stealthOpenerAttemptUntil = now + BotStealthOpeners.PositionAttemptMilliseconds;
                _nextStealthOpenerMoveTick = 0;
                _hasStealthOpenerPoint = false;
            }
            if (now >= _stealthOpenerAttemptUntil)
            {
                _stealthOpenerDoneFor = target;
                ResetStealthOpenerAttempt();
                return false;
            }
            bool front = BotStealthOpeners.InFrontHalf(target, BotBody);
            float distance = Math.Max(40f, Body.MeleeAttackRange - 30f);
            Vector3 spot = OnTheFloor(BotStealthOpeners.OpenerPosition(target, front, distance));
            bool spotMoved = !_hasStealthOpenerPoint || Vector3.DistanceSquared(_stealthOpenerPoint, spot) > 100f * 100f;
            if (spotMoved || now >= _nextStealthOpenerMoveTick && !Body.IsMoving)
            {
                Body.StopFollowing();
                Body.WalkTo(spot, Body.MaxSpeed);
                _stealthOpenerPoint = spot;
                _hasStealthOpenerPoint = true;
                _nextStealthOpenerMoveTick = now + 400;
            }
            return true;
        }

        private bool TryApproachAmbush(GameLiving target)
        {
            if (!BotRvrAmbush.CanApproach(BotBody, target)) return false;
            // Owner 2026-12-15: a target given up for the short opener step is forgotten when the bot leaves combat and comes back.
            if (_stealthOpenerDoneFor != null &&
                (!_stealthOpenerDoneFor.IsAlive || _stealthOpenerDoneFor.CurrentRegionID != Body.CurrentRegionID ||
                 !Body.IsStealthed && !Body.InCombat && !HasAggro))
                ResetStealthOpenerAttempt(clearDone: true);
            int range = Body.MeleeAttackRange;
            if (BotRangedCombat.IsDedicatedArcher((eCharacterClass)BotBody.CharacterClass.ID) &&
                BotRangedCombat.CanUse(BotBody, BotBody.Inventory.GetItem(eInventorySlot.DistanceWeapon)))
                range = 1_000;
            if (Body.IsWithinRadius(target, range))
                return TryStealthOpenerPositioning(target);
            // Owner 2026-11-26: an approach that is already hidden stays hidden beyond the old 2,000-unit entry range. Leaving stealth
            // there and entering it again on the way looked like a stealther dancing in and out of stealth. A bot that is not hidden yet
            // still starts hiding at the entry range.
            if (!BotRvrAmbush.HidesThroughApproach(Body.IsStealthed, Body.GetDistanceTo(target))) return false;
            bool wasStealthed = Body.IsStealthed;
            Body.Stealth(true);
            if (!Body.IsStealthed) return false; // A running song can legally prevent stealth.
            if (!wasStealthed)
                ResetStealthOpenerAttempt(clearDone: true);
            // The pet stays out of sight with the owner; it is summoned again once the fight begins (owner 2026-11-25).
            AutonomousAmbushStealth.ReleasePet(BotBody);
            // The follow stops one unit beyond its minimum, so ask for a point inside the range the check above uses.
            Body.Follow(target, (short)BotRvrAmbush.AmbushFollowDistance(range), (short)MAX_AGGRO_LIST_DISTANCE);
            return true;
        }

        private bool NeedsOffensiveSpellApplication(GameLiving target, Spell spell) =>
            spell != null && (spell.Duration == 0 || !LivingHasEffect(target, spell) ||
                spell.SpellType is eSpellType.DirectDamageWithDebuff or eSpellType.DamageSpeedDecrease);

        private int OffensiveApproachRange(GameLiving target)
        {
            int range = SpellApproachRange();
            // An Animist fights through its shrooms: stand where they reach the
            // target (1,000), not at nuke range (1,500), so every shroom can be
            // planted beside the Animist instead of out by the enemy.
            int shroomRange = BotAnimistPolicy.ShroomStandoffRange(BotBody);
            return shroomRange > 0 && range > 0 ? Math.Min(range, shroomRange) : range;
        }

        private int SpellApproachRange()
        {
            // SortSpells stores bolts and instant nukes outside HarmfulSpells.
            // Read the small learned list so those classes use their real range.
            return Body.Spells?.Where(spell => spell != null && spell.IsHarmful &&
                    spell.Level <= Body.Level && spell.Target is eSpellTarget.ENEMY or eSpellTarget.AREA or eSpellTarget.CONE &&
                    spell.SpellType is not eSpellType.Charm and not eSpellType.Amnesia and not eSpellType.Confusion and not eSpellType.Taunt &&
                    !AutonomousPetSupport.IsDisabledBotDamageShield(BotBody, spell) &&
                    AnimistSingleTargetPolicy.AllowsAutomatedSpell(BotBody, spell))
                .Select(spell => spell.Target == eSpellTarget.AREA && spell.Range <= 0
                    ? Math.Max(1, spell.Radius) : Math.Max(1, spell.CalculateEffectiveRange(Body)))
                .DefaultIfEmpty(0).Max() ?? 0;
        }

        private long _closerSpellApproachUntilTick;

        /// <summary>
        /// A watched pull that has not connected asks the caster to stand well
        /// inside its spell range for a while (a wandering target, awkward
        /// terrain, or a cast that kept failing at the edge of range).
        /// </summary>
        public void RequestCloserSpellApproach(long untilTick) => _closerSpellApproachUntilTick = untilTick;

        private long _archerMeleeFallbackUntilTick;

        /// <summary>
        /// A watched pull whose archer stalled close to its target (the native NPC
        /// attack treats ~300 units as melee distance for bows, while the bot keeps
        /// holding its bow there) fights it in melee for a while instead.
        /// </summary>
        public void RequestArcherMeleeFallback(long untilTick) => _archerMeleeFallbackUntilTick = untilTick;

        private bool ArcherMeleeFallbackActive => GameLoop.GameLoopTime < _archerMeleeFallbackUntilTick;

        private bool ApproachForOffensiveSpell(GameLiving target)
        {
            if (target?.IsAlive != true || Body.IsCrowdControlled ||
                !PrefersCurrentSpellRange())
                return false;

            int castRange = OffensiveApproachRange(target);
            if (castRange > 0 && GameLoop.GameLoopTime < _closerSpellApproachUntilTick)
                castRange = Math.Max(300, castRange * 6 / 10);
            // In range with a wall between (BotLineOfSight): it goes on approaching to get a clear line, as when out of range.
            if (castRange <= 0 || Body.IsWithinRadius(target, castRange) && !BotLineOfSight.Blocks(Body, target))
                return false;

            int desired = Math.Max(160, castRange - 100);
            // Walking into range is an intentional combat action. A resting
            // bot ignores follow orders, so an out-of-range target would
            // otherwise leave it standing still indefinitely.
            BotBody.WakeRecoveryRest();
            Body.StopAttack();
            Body.Follow(target,
                (short)Math.Clamp(desired, 160, short.MaxValue),
                (short)Math.Clamp((int)MAX_AGGRO_LIST_DISTANCE, 200, (int)short.MaxValue));
            return true;
        }

        private bool TryEngageUnderMeleePressure(GameLiving target)
        {
            if (target?.IsAlive != true || !Body.IsWithinRadius(target, Body.MeleeAttackRange + 35))
                return false;

            // Being close to an enemy is not itself an interruption. A caster
            // may legally finish a spell while the selected mob has not yet
            // attacked. SelfInterruptTime is also raised by the bot's own
            // melee swings, so only an external hit/targeted attack should
            // force the melee fallback.
            // LastInterrupter retains the last actor indefinitely; identity is
            // not proof of a current hit once the interruption window expires.
            bool actuallyUnderAttack = Body.IsBeingInterruptedByOther ||
                target == _recentDirectAttacker &&
                GameLoop.GameLoopTime - _recentDirectAttackTick <= 5_000;
            if (!actuallyUnderAttack)
                return false;

            // Owner 2026-11-26: an ambusher Hunter attacked in melee calls its pet at once, before answering.
            if (AutonomousAmbushStealth.MaySummonPetNow(BotBody, target))
                AutonomousPetSupport.SummonMissingMainPet(BotBody, ref _nextDeployablePetTick);

            // A player cannot repeatedly begin an interruptible cast while a mob
            // is standing on them. Stop the failed cast loop and defend with the
            // class-appropriate melee weapon until range is opened again.
            if (Body.IsCasting)
                Body.StopCurrentSpellcast();

            StopTwistedSong();
            SwitchToUsableMeleeWeapon();

            CheckOffensiveAbilities();
            TryUseInstantOffenseWhileMeleeing(target);
            CommandPetAttack(target);

            QueueUsableMeleeStyle();

            if (!Body.attackComponent.AttackState)
                Body.StartAttack(target);
            return true;
        }

        /// <summary>
        /// True when the caster knows attack spells but cannot pay for any of them.
        /// A spell that costs nothing (or none known) never counts as out of power.
        /// </summary>
        public static bool OutOfPower(IEnumerable<int> attackSpellCosts, int mana)
        {
            bool any = false;
            foreach (int cost in attackSpellCosts)
            {
                if (cost <= mana)
                    return false;
                any = true;
            }
            return any;
        }

        private bool OutOfPowerForOffense()
        {
            if (Body.Spells == null || BotBody == null)
                return false;
            return OutOfPower(Body.Spells
                .Where(spell => spell != null && spell.IsHarmful && spell.Level <= Body.Level &&
                    spell.Target is eSpellTarget.ENEMY or eSpellTarget.AREA or eSpellTarget.CONE &&
                    spell.SpellType is not eSpellType.Charm and not eSpellType.Amnesia and
                        not eSpellType.Confusion and not eSpellType.Taunt &&
                    !AutonomousPetSupport.IsDisabledBotDamageShield(BotBody, spell) &&
                    !BotSpellPower.BlocksAttackerRotation(BotBody, spell) &&
                    !IsOutclassedDamageSpell(spell) &&
                    AnimistSingleTargetPolicy.AllowsAutomatedSpell(BotBody, spell))
                .Select(spell => BotBody.PowerCost(spell)), Body.Mana);
        }

        /// <summary>
        /// Bots always fight with their best damage ranks. A damage spell is skipped
        /// when a higher rank of the same kind is known, or when it is under half the
        /// level of the bot's best damage spell (the top rank of a barely trained
        /// line, e.g. a level 4 lifedrain on a level 50 Bonedancer, hits for 1). When
        /// the real spells cost more power than the bot has, it melees instead.
        /// </summary>
        public static bool IsOutclassedDamageSpell(Spell spell, IEnumerable<Spell> known, int casterLevel)
        {
            if (spell == null || !spell.IsHarmful || !BotCasterPriority.IsDamage(spell))
                return false;
            int best = 0;
            foreach (Spell other in known)
            {
                if (other == null || other == spell || !other.IsHarmful || other.Level > casterLevel ||
                    !BotCasterPriority.IsDamage(other))
                    continue;
                best = Math.Max(best, other.Level);
                if (other.Level > spell.Level && other.SpellType == spell.SpellType &&
                    other.Target == spell.Target && (other.Radius > 0) == (spell.Radius > 0) &&
                    (other.CastTime <= 0) == (spell.CastTime <= 0) && other.IsPBAoE == spell.IsPBAoE)
                    return true;
            }
            return best - spell.Level >= 5 && spell.Level * 2 < best;
        }

        private bool IsOutclassedDamageSpell(Spell spell) =>
            Body?.Spells != null && IsOutclassedDamageSpell(spell, Body.Spells, Body.Level);

        /// <summary>
        /// A caster (pet classes included) with no power for any attack spell walks
        /// in and fights with its staff alongside its pet, then casts again as soon
        /// as it can pay for a spell. A Necromancer's shade has no melee.
        /// </summary>
        private bool TryOutOfPowerMelee(GameLiving target)
        {
            if (target?.IsAlive != true || Body.IsCasting ||
                BotBody?.CharacterClass?.ID == (int)eCharacterClass.Necromancer ||
                !GameServer.ServerRules.IsAllowedToAttack(Body, target, true) ||
                !OutOfPowerForOffense())
                return false;

            StopTwistedSong();
            SwitchToUsableMeleeWeapon();
            CheckOffensiveAbilities();
            CommandPetAttack(target);
            QueueUsableMeleeStyle();
            // Re-issue the attack (which restarts the melee chase) when the target ran
            // off, e.g. after aggroing a distant party member.
            if (!Body.attackComponent.AttackState || Body.TargetObject != target ||
                !IsMeleeChasing(target) && !Body.IsWithinRadius(target, Body.MeleeAttackRange))
            {
                Body.TargetObject = target;
                Body.StartAttack(target);
            }
            return true;
        }

        /// <summary>
        /// Owner 2026-10-28: in a battleground the opposing bots changed target to hit the pets (a pet that struck the bot became
        /// its direct attacker, or its threat rose above the player's). A player is always preferred over its pet: the pet's
        /// owner when it is there to be attacked, else the player with the most threat on the list.
        /// </summary>
        private GameLiving PreferPlayerOverPet(GameLiving chosen)
        {
            GameBot bot = BotBody;
            // Owner 2026-11-25: every owned pet is a player's or a bot's pet, so it is only met in PvP; the rule no longer depends on the
            // zone or on the bot's objective (a bot on a PvE task in a frontier was leaving the owner alone and hitting the pet). The
            // necromancer's servant and a monster's pet are still not "player pets" (AutonomousPetTargeting.IsPlayerPet).
            if (chosen == null || !AutonomousPetTargeting.IsPlayerPet(chosen))
                return chosen;

            // A mesmerized or rooted player is left alone while something else is fighting (BotBrain.CrowdControlRespect). A hidden owner is
            // usable when the bot's own sight (the player rule) detects it.
            bool Usable(GameLiving candidate) => candidate != null && candidate != bot &&
                                                 BotRvrAmbush.SeesHidden(bot, candidate, Body.GetDistanceTo(candidate), Body.GetAngle(candidate)) &&
                                                 !IsBreakablyControlled(candidate) &&
                                                 Body.IsWithinRadius(candidate, 2_000) && CanDefendAgainst(candidate);
            GameLiving owner = (chosen as GameNPC)?.Brain is IControlledBrain petBrain ? petBrain.GetLivingOwner() : null;
            GameLiving preferred = Usable(owner) ? owner
                : AggroList.Where(pair => pair.Key is GamePlayer or GameBot && !AutonomousPetTargeting.IsPlayerPet(pair.Key) && Usable(pair.Key))
                    .OrderByDescending(pair => pair.Value.Base).Select(pair => pair.Key).FirstOrDefault();
            // Nobody on the aggro list: any enemy player or bot standing close and in view is still a better target than a pet.
            preferred ??= NearbyEnemyPlayerInView(bot, Usable);
            if (preferred == null)
            {
                // Rule 2 (owner 2026-11-25): a pet on a healer of the group is not attacked; without a control spell it is ignored, not
                // turned into a damage target.
                if (AutonomousPetTargeting.HarassesGroupHealer(chosen, bot?.Group))
                    return null;
                return chosen;
            }
            if (!AggroList.ContainsKey(preferred))
                AddToAggroList(preferred, Math.Max(100, preferred.EffectiveLevel * 12));
            return preferred;
        }

        private const int PET_SWAP_SEARCH_RADIUS = 2_000;

        private GameLiving NearbyEnemyPlayerInView(GameBot bot, Func<GameLiving, bool> usable)
        {
            var nav = PathfindingProvider.Instance;
            if (!nav.IsAvailable || !nav.HasNavmesh(Body.CurrentZone))
                return null;
            return Body.GetPlayersInRadius(PET_SWAP_SEARCH_RADIUS).Cast<GameLiving>()
                .Concat(Body.GetNPCsInRadius(PET_SWAP_SEARCH_RADIUS).OfType<GameBot>())
                .Where(candidate => candidate.Realm != bot.Realm && candidate.Realm != eRealm.None && usable(candidate))
                .OrderBy(candidate => Body.GetDistanceTo(candidate)).Take(6)
                .FirstOrDefault(candidate => nav.HasLineOfSight(Body.CurrentZone, new(Body.X, Body.Y, Body.Z),
                    new(candidate.X, candidate.Y, candidate.Z), nav.DefaultFilters));
        }

        /// <summary>
        /// A bot already fighting a live enemy keeps hitting it for a moment (BotReactionDelay.Retarget) before it turns on
        /// a new attacker, so an arrow landing does not swing it round the same instant. Not while it protects a group member.
        /// </summary>
        private GameLiving HoldTargetBriefly(GameObject previous, GameLiving chosen, bool protecting)
        {
            if (chosen == null || protecting || previous is not GameLiving old || old == chosen || !old.IsAlive ||
                old.ObjectState != GameObject.eObjectState.Active || old.CurrentRegion != Body.CurrentRegion ||
                !AggroList.ContainsKey(old))
            {
                _retargetCandidate = null;
                _retargetReadyAt = 0;
                return chosen;
            }
            // Owner 2026-11-25: the pet on a healer is not held as a stale target; the bot leaves it at once, stun or not.
            if (AutonomousPetTargeting.HarassesGroupHealer(old, BotBody?.Group))
            {
                _retargetCandidate = null;
                _retargetReadyAt = 0;
                return chosen;
            }

            long now = GameLoop.GameLoopTime;
            if (_retargetCandidate != chosen)
            {
                _retargetCandidate = chosen;
                _retargetReadyAt = now + BotReactionDelay.Next(BotReactionDelay.Retarget);
            }
            if (BotReactionDelay.StillReacting(now, _retargetReadyAt))
                return old;

            _retargetCandidate = null;
            _retargetReadyAt = 0;
            return chosen;
        }

        private GameLiving RecentDirectAttacker()
        {
            GameLiving attacker = _recentDirectAttacker;
            if (attacker?.IsAlive != true || attacker.ObjectState != GameObject.eObjectState.Active ||
                attacker.CurrentRegion != Body.CurrentRegion ||
                GameLoop.GameLoopTime - _recentDirectAttackTick > 5_000 ||
                !Body.IsWithinRadius(attacker, MAX_AGGRO_LIST_DISTANCE) || !CanDefendAgainst(attacker))
            {
                _recentDirectAttacker = null;
                return null;
            }

            return attacker;
        }

        private void QueueUsableMeleeStyle()
        {
            // Owner 2026-11-25: a pet on a healer is never hit with an ordinary melee style; only the stun style below, while
            // MeleePetToControl holds it (an explicit player order still wins).
            if (Body.TargetObject is GameLiving petTarget && _meleePetControlTarget != petTarget &&
                AutonomousPetTargeting.HarassesGroupHealer(petTarget, BotBody?.Group) &&
                CompanionEngagementMode.ForcedAssistTarget(Body) != petTarget && CurrentForcedTarget() != petTarget)
            {
                Body.StopAttack();
                Body.styleComponent.NextCombatStyle = null;
                Body.TargetObject = null;
                return;
            }
            if (Body.styleComponent.NextCombatStyle != null || Body.ActiveWeapon == null)
                return;
            // Owner 2026-11-25: on the pet that attacks a healer only the stun style is worth a swing; after the stun (or after two
            // swings) the bot leaves the pet, it does not fall back to a damage style.
            if (_meleePetControlTarget != null && Body.TargetObject == _meleePetControlTarget)
            {
                Style stun = BotMeleeStylePolicy.SelectStun(BotBody,
                    Body.attackComponent.attackAction.LastAttackData, _meleePetControlTarget);
                if (stun == null || _meleePetControlSwings >= 2)
                {
                    FinishMeleePetControl();
                    return;
                }
                _meleePetControlSwings++;
                Body.styleComponent.NextCombatStyle = stun;
                return;
            }
            // Owner 2026-12-19: an ordinary pick is no longer queued. A bot's queued style is not cleared after the swing (a
            // player's is), so a queued pick was swung again and again and the per-swing choice (combo, positional, anytime at
            // random by growth) never ran; NpcAttackAction picks it at every swing. Only deliberate styles stay queued: the stun
            // above, the tank's taunt (TryPriorityTaunt), the stealth opener.
        }

        private bool SwitchToUsableMeleeWeapon()
        {
            if (BotBody?.CharacterClass?.ID == (int)eCharacterClass.Savage)
            {
                if (!SavageBotWeaponPolicy.TryBestActiveSlot(BotBody, out eActiveWeaponSlot savageSlot))
                    return false;
                if (Body.ActiveWeaponSlot != savageSlot)
                    Body.SwitchWeapon(savageSlot);
                return true;
            }

            DbInventoryItem rightHand = BotBody?.Inventory?.GetItem(eInventorySlot.RightHandWeapon);
            DbInventoryItem leftHand = BotBody?.Inventory?.GetItem(eInventorySlot.LeftHandWeapon);
            DbInventoryItem twoHand = BotBody?.Inventory?.GetItem(eInventorySlot.TwoHandWeapon);
            bool rightUsable = BotWeaponStats.FitsConfiguredSlot(BotBody, rightHand, eInventorySlot.RightHandWeapon);
            bool leftUsable = BotWeaponStats.CanUseMelee(BotBody, leftHand);
            bool twoHandUsable = BotWeaponStats.FitsConfiguredSlot(BotBody, twoHand, eInventorySlot.TwoHandWeapon);
            // The standard attack action requires a real primary-hand weapon.
            // An off-hand-only persisted loadout is not combat-ready; weapon
            // reconciliation will move/create a legal primary weapon instead.
            bool oneHandUsable = rightUsable;
            bool preferTwoHand = PreferTwoHandedSlot(twoHandUsable, oneHandUsable,
                BotBody.BotSpec?.Is2H == true ||
                BotBody.CharacterClass.ClassType == eClassType.ListCaster ||
                BotBody.CharacterClass.ID is (int)eCharacterClass.Friar or (int)eCharacterClass.Valewalker);

            if (preferTwoHand)
            {
                if (Body.ActiveWeaponSlot != eActiveWeaponSlot.TwoHanded)
                    Body.SwitchWeapon(eActiveWeaponSlot.TwoHanded);
                return true;
            }

            if (oneHandUsable)
            {
                if (Body.ActiveWeaponSlot != eActiveWeaponSlot.Standard)
                    Body.SwitchWeapon(eActiveWeaponSlot.Standard);
                return true;
            }

            return false;
        }

        /// <summary>
        /// The two-handed slot is used only when it holds a usable weapon. A two-handed build
        /// that has no usable two-hander yet (a level 1 Skald, a Paladin or Armsman before its
        /// two-handed ability) fights with whatever one-hander it has meanwhile.
        /// </summary>
        public static bool PreferTwoHandedSlot(bool twoHandUsable, bool oneHandUsable, bool twoHandedBuild) =>
            twoHandUsable && (!oneHandUsable || twoHandedBuild);

        private void TryUseInstantOffenseWhileMeleeing(GameLiving target)
        {
            if (target?.IsAlive != true || Body.InstantHarmfulSpells == null)
                return;

            Body.TargetObject = target;
            foreach (Spell spell in Body.InstantHarmfulSpells
                         .Where(spell => spell != null && spell.Level <= Body.Level)
                         .OrderByDescending(spell => spell.Level))
            {
                if (CheckInstantOffensiveSpells(spell))
                    break;
            }
        }

        private void HoldSupportCombat()
        {
            Body.StopAttack();
            if (!UsesDefensiveOnlyPet) Body.ControlledBrain?.Disengage();
            // A mez or stun on an add (TryPveAddControl) is a support action and finishes.
            if (Body.IsCasting && Body.castingComponent?.SpellHandler?.Spell is { IsHarmful: true } casting &&
                !IsAddControlSpell(casting))
                Body.StopCurrentSpellcast();
        }

        private void PerformGroupSupport()
        {
            if (CompanionFollowPolicy.SendsDruidPet(BotBody))
                TryCommandCompanionDruidPet(CalculateNextAttackTarget());
            // Owner 2026-12-15 (BossFightTactics): a healer given a place around an epic boss holds it instead of its station.
            if (UsesStationInFight && !BossFightMode.HoldsPlace(BotBody))
            {
                PerformStationSupport();
                return;
            }
            HoldSupportCombat();
            if (!CheckHeals() && !TryPvpCrowdControl() && !TryPveAddControl() && !TryGroupCelerity())
                CheckSpells(eCheckSpellType.Defensive);
            if (BotBody.IsPlayerLedGroup)
            {
                if (!Body.IsCasting && Body.castingComponent?.HasPendingSkillRequests != true)
                    FollowFormation();
                else
                    FollowDuringMobileSong();
            }
        }

        private void FollowDuringMobileSong()
        {
            if (BotBody?.IsPlayerLedGroup == true && !BotBody.IsRecoveryResting &&
                !BotBody.IsIncapacitated && !BotBody.IsOnStableMasterRoute &&
                BotSongTwistPolicy.HasMobileSongCast(Body))
                FollowFormation();
        }

        private void TryCommandCompanionDruidPet(GameLiving target)
        {
            if (!CompanionFollowPolicy.SendsDruidPet(BotBody) || target?.IsAlive != true ||
                !CanAggroTarget(target) || !CompanionEngagementMode.Allows(Body, target) ||
                !Body.IsWithinRadius(target, GROUP_DEFENSE_ASSIST_RADIUS) ||
                Body.ControlledBrain is not { Body: { IsAlive: true } } pet) return;
            // The Druid remains a support actor. Only its pet gets an attack
            // order, and an existing matching order is not restarted each tick.
            if (pet is ControlledMobBrain controlled && controlled.OrderedAttackTarget == target) return;
            pet.Attack(target);
        }

        private void FollowTravelingCompanionPerformer()
        {
            // Only player-led /spawn performers: ordinary gamebot route and
            // scheduling rules are untouched. Optional upkeep can otherwise
            // return before the FOLLOW state's mobile-song movement branch.
            if (BotBody is not { IsTemporaryGroupHelper: true, IsAutonomousWorldBot: false,
                    IsRecoveryResting: false, IsOnStableMasterRoute: false, IsAlive: true } bot ||
                !IsClassicSongClass(bot) || !bot.IsPlayerLedGroup || bot.IsIncapacitated ||
                bot.InCombat || HasAggro || bot.IsAttacking ||
                FSM.GetCurrentState()?.StateType != eFSMStateType.FOLLOW ||
                AssistedPlayer is not { IsAlive: true, IsMoving: true } leader ||
                leader.CurrentRegion != bot.CurrentRegion ||
                (bot.IsCasting || bot.castingComponent?.HasPendingSkillRequests == true) &&
                    !BotSongTwistPolicy.HasMobileSongCast(bot))
                return;

            FollowFormation();
            _lastPerformerFollowTick = GameLoop.GameLoopTime;
        }

        private bool IsTankClass => BotPartyRoles.IsTank(BotBody);

        public bool TryAssistAutonomousPveCombat()
        {
            if (BotBody?.IsAutonomousWorldBot != true || BotBody.IsPlayerLedGroup ||
                BotBody.IsTemporaryGroupHelper || Body.Group is not Group assistGroup)
                return false;

            // Use the party's actual combat targets, not a new camp search.
            // The controller must then yield to the normal combat FSM so support,
            // pet attacks and movement into spell/melee range can execute.
            GameLiving target = assistGroup.GetMembersInTheGroup()
                .Where(member => member != Body && member?.IsAlive == true &&
                    member.CurrentRegion == Body.CurrentRegion &&
                    (member.InCombat || member.IsAttacking))
                .Select(member => member.TargetObject as GameLiving)
                .Where(candidate => CanDefendAgainst(candidate) &&
                    Body.IsWithinRadius(candidate, GROUP_DEFENSE_ASSIST_RADIUS))
                .OrderBy(candidate => Body.GetDistanceTo(candidate))
                .FirstOrDefault();
            if (target == null)
                return false;

            AddToAggroList(target, 1);
            FSM.SetCurrentState(eFSMStateType.AGGRO);
            return HasAggro;
        }

        private GameLiving FindProtectionTarget()
        {
            Group protectGroup = Body?.Group;
            if (!IsTankClass || protectGroup == null)
                return null;
            // Owner 2026-12-17: in RvR the tank protects casters, healers and players only, melee threats first (RvR fight module, bots/rvrfight).
            if (UsesRvrTankRules)
                return FindRvrProtectionTarget();

            // Owner 2026-11-23: the tank is not on its own protection list, and every
            // player outranks the other protected members. The monster hitting the tank
            // was always the nearest candidate and beat a caster or another member.
            HashSet<GameLiving> protectedMembers = protectGroup.GetMembersInTheGroup()
                .Where(member => member != Body && member?.IsAlive == true && member.CurrentRegionID == Body.CurrentRegionID &&
                                 Body.IsWithinRadius(member, GROUP_DEFENSE_ASSIST_RADIUS))
                .ToHashSet();
            if (protectedMembers.Count == 0)
                return null;

            IEnumerable<GameLiving> candidates = AggroList.Keys
                .Concat(Body.GetNPCsInRadius(2600).Cast<GameLiving>())
                .Concat(Body.GetPlayersInRadius(2600).Cast<GameLiving>())
                .Distinct();
            return candidates
                .Where(candidate => candidate?.IsAlive == true &&
                                    // Owner 2026-11-25: a pet is not a peel target (rule 1); a pet on a healer is controlled instead
                                    // (rule 2, BotBrain.PvpCrowdControl). The necromancer's servant is not a pet and stays peelable.
                                    !AutonomousPetTargeting.IsPlayerPet(candidate) &&
                                    candidate.TargetObject is GameLiving victim &&
                                    protectedMembers.Contains(victim) &&
                                    CanAggroTarget(candidate))
                .OrderBy(candidate => ProtectionPriority(
                    candidate.TargetObject is GamePlayer,
                    candidate.TargetObject is GameBot { Brain: BotBrain { IsHealer: true } },
                    candidate.TargetObject is GameBot caster && PrefersSpellRange(caster.CharacterClass, grouped: true)))
                .ThenBy(candidate => BotBody.IsPlayerLedGroup ? (candidate.TargetObject?.HealthPercent ?? 100) : 0)
                .ThenBy(candidate => Body.GetDistanceTo(candidate))
                .FirstOrDefault();
        }

        /// <summary>Who a tank peels for first: any player, then healers, then pure casters, then everyone else.</summary>
        public static int ProtectionPriority(bool victimIsPlayer, bool victimIsHealer, bool victimIsCaster) =>
            victimIsPlayer ? 0 : victimIsHealer ? 1 : victimIsCaster ? 2 : 3;

        private bool TryPriorityTaunt(GameLiving target)
        {
            if (!IsTankClass || target?.TargetObject is not GameLiving victim || Body.Group is not Group tauntGroup ||
                victim.Group != tauntGroup || !tauntGroup.IsInTheGroup(victim) ||
                victim.CurrentRegionID != Body.CurrentRegionID ||
                !Body.IsWithinRadius(victim, GROUP_DEFENSE_ASSIST_RADIUS))
                return false;

            if (GameLoop.GameLoopTime >= _nextPriorityTauntTick)
            {
                // Instant taunts (no cast time, like the Sluaghbinder's) are
                // sorted into InstantHarmfulSpells, so look in both lists.
                Spell taunt = (Body.HarmfulSpells ?? Enumerable.Empty<Spell>())
                    .Concat(Body.InstantHarmfulSpells ?? Enumerable.Empty<Spell>())
                    .Where(spell => spell.SpellType == eSpellType.Taunt &&
                                    Body.GetSkillDisabledDuration(spell) <= 0 &&
                                    Body.Mana >= BotBody.PowerCost(spell) &&
                                    Body.IsWithinRadius(target, Math.Max(500, spell.Range)))
                    .OrderByDescending(spell => spell.Level)
                    .FirstOrDefault();
                if (taunt != null)
                {
                    _nextPriorityTauntTick = GameLoop.GameLoopTime + 2500;
                    return Body.CastSpell(taunt, m_mobSpellLine);
                }
            }

            Style tauntStyle = BotBody.StylesTaunt?
                .Where(style => style.Level <= Body.Level)
                .OrderByDescending(style => style.Level)
                .FirstOrDefault();
            if (tauntStyle != null)
            {
                Body.styleComponent.NextCombatStyle = tauntStyle;
                Body.styleComponent.NextCombatBackupStyle = BotBody.StylesAnytime?
                    .Where(style => style.Level <= Body.Level)
                    .OrderByDescending(style => style.Level)
                    .FirstOrDefault();
            }

            return false;
        }

        public void CheckOffensiveAbilities()
        {
            if (Body.AbilityCount <= 0)
                return;

            foreach (Ability ab in Body.GetAllAbilities())
            {
                if (Body.GetSkillDisabledDuration(ab) == 0)
                {
                    switch (ab.KeyName)
                    {
                        case Abilities.Berserk:
                        {
                            if (Body.TargetObject is GameLiving target)
                            {
                                if (Body.IsWithinRadius(Body.TargetObject, Body.MeleeAttackRange) &&
                                    GameServer.ServerRules.IsAllowedToAttack(Body, target, true))
                                {
                                    var berserk = new BerserkECSGameEffect(
                                        new ECSGameEffectInitParams(Body, BerserkAbilityHandler.DURATION, 1));

                                    // Constructing an ECS effect does not activate it. Only consume
                                    // the reuse timer after the frenzy was accepted by the effect
                                    // service, otherwise bots silently waste Berserk every seven minutes.
                                    if (berserk.Start())
                                        Body.DisableSkill(ab, 420000);
                                }
                            }
                            break;
                        }

                        case Abilities.Stag:
                        {
                            if (Body.TargetObject is GameLiving target)
                            {
                                if (Body.IsWithinRadius(Body.TargetObject, Body.MeleeAttackRange) &&
                                    GameServer.ServerRules.IsAllowedToAttack(Body, target, true))
                                {
                                    new StagECSGameEffect(new ECSGameEffectInitParams(Body, StagAbilityHandler.DURATION * 1000, 1), ab.Level);
                                    Body.DisableSkill(ab, StagAbilityHandler.DURATION * 5000);
                                }
                            }
                            break;
                        }
                    }
                }
            }
        }

        #endregion

        #region Spells

        public enum eCheckSpellType
        {
            Offensive,
            Defensive,
            CrowdControl
        }

        protected static SpellLine m_mobSpellLine = SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells);

        public virtual bool CheckSpells(eCheckSpellType type)
        {
            if (Body == null || Body.Spells == null || Body.Spells.Count <= 0)
                return false;

            // Owner 2026-12-16: companions never use harmful magic on doors. This also closes the
            // NpcAttackAction.PrepareMeleeAttack call to CheckSpells before each swing, which used
            // to bypass casterAtDoor. A pure caster still never casts at a keep door (owner 2026-10-31).
            if (type == eCheckSpellType.Offensive &&
                (CompanionDoorPolicy.NeverCastsMagicAtDoor(Body, Body.TargetObject) ||
                 (Body.TargetObject is DOL.GS.Keeps.GameKeepDoor && PrefersCurrentSpellRange())))
                return false;

            // CastSpell starts an asynchronous cast/animation. Re-entering
            // this selector on every AI pulse while that cast is still active
            // makes Wizards, Necromancers and other ranged casters repeatedly
            // select/interrupt their own spell. Treat an active cast as the
            // completed decision for this pulse and wait for the native cast
            // pipeline to finish.
            if (Body.IsCasting || Body.castingComponent?.HasPendingSkillRequests == true)
                return true;

            // Necromancer commands finish on the shade first, then the servant
            // performs the real cast. Do not enqueue another command while the
            // servant is still casting or has a queued spell; that produced the
            // visible rapid-fire loop and repeatedly replaced pending actions.
            if (Body.ControlledBrain is NecromancerPetBrain necromancerPetBrain &&
                necromancerPetBrain.HasPendingBotCommand)
                return true;

            bool casted = false;
            List<Spell> spellsToCast = new();

            if (CheckHeals())
                return true;

            // A classic Necromancer does not cast its servant attacks directly.
            // The shade issues a PetSpell wrapper and the native
            // NecromancerPetBrain queues/executes its SubSpellID on the zombie.
            // Most wrappers are instant and therefore never entered the generic
            // interruptible-spell selector below; handle that command pipeline
            // explicitly while retaining all native cost, queue, range and
            // servant-cast behavior.
            if (TryIssueNecromancerServantCommand(type))
                return true;

            if (!casted && type == eCheckSpellType.Defensive)
            {
                if (Body.CanCastMiscSpells)
                    casted = CheckDefensiveSpells(Body.MiscSpells);
            }
            else if (!casted && type == eCheckSpellType.Offensive)
            {
                if (TryPvpCrowdControl()) return true;
                // The pet on a healer is controlled (spell above, melee stun in the attack branch), never damaged: no offensive
                // spell is cast on it, whichever member the bot is. An explicit player order to a companion still wins.
                if (Body.TargetObject is GameLiving petTarget &&
                    AutonomousPetTargeting.HarassesGroupHealer(petTarget, Body.Group) &&
                    CompanionEngagementMode.ForcedAssistTarget(Body) != petTarget && CurrentForcedTarget() != petTarget)
                    return false;
                if (TryBardPveAddMez()) return true;
                if (TryPveAddControl()) return true;
                if (TryGroupCelerity()) return true;
                if (TryShamanPveAddRoot()) return true;
                if (TryShortCombatShield()) return true;
                if (BotBody.CharacterClass.ID == (int)eCharacterClass.Cleric)
                {
                    if (!Util.Chance(Math.Max(5, Body.ManaPercent - 50)))
                        return false;
                }

                // Check instant spells
                if (Body.CanCastInstantHarmfulSpells)
                {
                    IEnumerable<Spell> instantOffense = Body.InstantHarmfulSpells;
                    if (UsesMinstrelHybridCombat)
                        instantOffense = instantOffense.OrderByDescending(BotCasterPriority.IsDamage);
                    foreach (Spell spell in instantOffense)
                    {
                        bool meleePressure = Body.IsBeingInterruptedByOther &&
                            Body.IsWithinRadius(Body.TargetObject, Body.MeleeAttackRange + 35);
                        if (!BotCasterPriority.AllowInstant(spell, PrefersCurrentSpellRange(), meleePressure))
                            continue;
                        if (CheckInstantOffensiveSpells(spell))
                            return true;
                    }
                }

                if (Body.CanCastInstantMiscSpells)
                {
                    IEnumerable<Spell> instantMisc = Body.InstantMiscSpells;
                    if (BotBody.CharacterClass.ID == (int)eCharacterClass.Savage)
                        instantMisc = instantMisc.OrderBy(spell => SavageBotCombatPolicy.BuffPriority(spell.SpellType));
                    foreach (Spell spell in instantMisc)
                    {
                        if (CheckInstantDefensiveSpells(spell))
                            return true;
                    }
                }

                // Autonomous Minstrels try available instants first, then close
                // with their real weapon. No spell, cooldown, or low power must
                // leave a level-1 (or higher) Minstrel waiting at spell range.
                if (UsesMinstrelHybridCombat)
                    return false;

                // Nightshade melee focus
                if (BotBody.CharacterClass.ID == (int)eCharacterClass.Nightshade)
                    return false;

                // A point blank spell with a cast time: cast in place, or walk in while the group holds the monsters.
                if (TryPointBlankArea())
                    return true;

                // A pet being hit, power to save: the pet focus shield instead of nukes (BotPetFocusShieldPolicy).
                if (Body.ManaPercent <= BotPetFocusShieldPolicy.MaxPowerPercent && TryStartPetFocusShield(false))
                    return true;

                // Melee hybrids prefer melee when in range
                if (!PrefersCurrentSpellRange() && (BotBody.CanUsePositionalStyles || BotBody.CanUseAnytimeStyles) && (Body.IsWithinRadius(Body.TargetObject, 550) || Body.ManaPercent <= 10))
                    return false;

                if (BotBody.CanCastCrowdControlSpells)
                {
                    int ccChance = 50;

                    GameLiving livingTarget = Body.TargetObject as GameLiving;

                    if (livingTarget?.TargetObject == Body && Body.IsWithinRadius(Body.TargetObject, 500))
                        ccChance = 95;

                    if ((!PrefersCurrentSpellRange() || Body.IsBeingInterruptedByOther) && Util.Chance(ccChance))
                    {
                        foreach (Spell spell in BotBody.CrowdControlSpells)
                        {
                            // Never mesmerize the monster this bot is trying to kill:
                            // the next hit breaks it, so the cast only delays the fight
                            // (solo level 1 Healers spent turns mezzing their own
                            // target). PvP control and Bard add-mez use separate paths;
                            // stuns stay allowed since they give free hits.
                            if (Body.TargetObject is GameNPC and not GameBot &&
                                spell.SpellType is eSpellType.Mesmerize or eSpellType.Mez)
                                continue;
                            if (CanCastOffensiveSpell(spell) && !LivingHasEffect((GameLiving)Body.TargetObject, spell))
                                spellsToCast.Add(spell);
                        }
                    }
                }

                if (BotBody.CanCastBolts && spellsToCast.Count < 1)
                {
                    foreach (Spell spell in BotBody.BoltSpells)
                    {
                        if (CanCastOffensiveSpell(spell))
                            spellsToCast.Add(spell);
                    }
                }

                if (spellsToCast.Count < 1)
                {
                    if (Body.CanCastHarmfulSpells)
                    {
                        foreach (Spell spell in Body.HarmfulSpells)
                        {
                            if (spell.SpellType == eSpellType.Charm ||
                                spell.SpellType == eSpellType.Amnesia ||
                                spell.SpellType == eSpellType.Confusion ||
                                spell.SpellType == eSpellType.Taunt)
                                continue;

                            if (CanCastOffensiveSpell(spell))
                                spellsToCast.Add(spell);
                        }
                    }
                }

                // Nothing else to cast while the pet is being hit: the shield, above 60% power too.
                if (spellsToCast.Count == 0 && TryStartPetFocusShield(true))
                    return true;

                if (spellsToCast.Count > 0)
                {
                    // Do not roll a DoT/debuff already on this mob and mistake
                    // its refusal for a reason to abandon ranged combat.
                    spellsToCast.RemoveAll(spell => !NeedsOffensiveSpellApplication((GameLiving)Body.TargetObject, spell));
                    if (spellsToCast.Count == 0) return Body.IsCasting;
                    if (PrefersCurrentSpellRange() &&
                        spellsToCast.Exists(spell => spell.Range > Body.MeleeAttackRange))
                        spellsToCast.RemoveAll(spell => spell.Range <= Body.MeleeAttackRange);
                    if (PrefersCurrentSpellRange() && spellsToCast.Exists(BotCasterPriority.IsDamage))
                        spellsToCast.RemoveAll(spell => !BotCasterPriority.IsDamage(spell));
                    bool shamanHybrid = ShamanBotCombatPolicy.IsHybrid((eCharacterClass)BotBody.CharacterClass.ID);
                    // Two or more monsters in the fight within an area damage spell's reach: that spell, when its total
                    // beats the best single nuke. Area spells that would wake a mez or pull a monster are dropped here.
                    Spell areaChoice = ChooseAreaDamage(spellsToCast, Body.TargetObject as GameLiving);
                    if (spellsToCast.Count == 0) return Body.IsCasting;
                    Spell spellToCast = areaChoice ?? (shamanHybrid
                        ? spellsToCast.OrderBy(ShamanBotCombatPolicy.RotationPriority)
                            .ThenByDescending(spell => spell.Level).First()
                        : BotBody.IsEndgameCompanion
                        ? TemporaryCompanionBalance.HighestSpell(spellsToCast)
                        : spellsToCast[Util.Random(spellsToCast.Count - 1)]);

                    if (spellToCast.Uninterruptible || !Body.IsBeingInterrupted)
                        casted = CheckOffensiveSpells(spellToCast);
                    else if (shamanHybrid && ShamanBotCombatPolicy.HoldMeleeForCast(true,
                                 Body.IsBeingInterruptedByOther, Body.IsBeingSelfInterrupted))
                    {
                        // A ready nuke or an expired damage over time ends the
                        // melee: stop swinging so the Shaman's own swing timer
                        // runs out and the cast starts on a following turn.
                        Body.StopAttack();
                        return true;
                    }
                    // Bots never use Quickcast. Instants remain available above;
                    // an interrupted ordinary cast waits for its legal window.
                }
            }

            return casted || Body.IsCasting;
        }

        private bool TryIssueNecromancerServantCommand(eCheckSpellType type)
        {
            if (BotBody?.CharacterClass?.ID != (int)eCharacterClass.Necromancer ||
                type != eCheckSpellType.Offensive ||
                Body.ControlledBrain is not NecromancerPetBrain servantBrain ||
                servantBrain.Body?.IsAlive != true ||
                servantBrain.Body.ObjectState is not GameObject.eObjectState.Active ||
                GameLoop.GameLoopTime < _nextNecromancerCommandTick ||
                Body.IsCasting || servantBrain.HasPendingBotCommand)
                return false;

            GameLiving target;
            IEnumerable<Spell> commands = Body.Spells
                .Where(spell => spell != null && spell.SpellType == eSpellType.PetSpell &&
                                spell.SubSpellID > 0 && spell.Level <= Body.Level &&
                                Body.GetSkillDisabledDuration(spell) <= 0 &&
                                Body.Mana >= BotBody.PowerCost(spell));

            target = Body.TargetObject as GameLiving;
            if (target?.IsAlive != true || !GameServer.ServerRules.IsAllowedToAttack(Body, target, true))
                return false;

            // Helpful servant commands are exclusively maintained by
            // AutonomousPetSupport. Keeping them out of this combat selector
            // prevents a second cooldown/queue from recasting buffs or treating
            // one-shot power transfer as idle upkeep.
            GameLiving servant = servantBrain.Body;
            commands = commands.Where(spell => spell.IsHarmful &&
                Body.IsWithinRadius(target, Math.Max(1, spell.CalculateEffectiveRange(Body))) &&
                ServantCanReach(target, spell) &&
                ServantPayloadNeedsApplication(target, spell));

            // One command per servant line (the highest learned rank of each payload kind), so every line gets used.
            // Taking the four highest-level commands overall kept out the lower-level area debuffs (Shroud of
            // Affliction, Vortex of Anguish) whenever damage lines had higher ranks (owner report 2026-10-15).
            Spell[] best = commands
                .GroupBy(ServantCommandKind)
                .Select(line => line.OrderByDescending(spell => spell.Level).ThenByDescending(spell => spell.SubSpellID).First())
                .ToArray();
            if (best.Length == 0)
                return false;

            // A debuff the target does not have yet goes first, on a single enemy as on a pack: area debuffs are worth
            // casting on one target too.
            Spell[] debuffs = best.Where(spell => SkillBase.GetSpellByID(spell.SubSpellID) is { } payload && IsServantDebuff(payload)).ToArray();
            Spell command = debuffs.Length > 0
                ? debuffs[Random.Shared.Next(debuffs.Length)]
                : BotBody.IsEndgameCompanion
                    ? TemporaryCompanionBalance.HighestSpell(best)
                    : best[Random.Shared.Next(best.Length)];
            GameObject oldTarget = Body.TargetObject;
            Body.TargetObject = target;
            bool cast = Body.CastSpell(command, ResolveKnownSpellLine(command), false);
            Body.TargetObject = oldTarget;
            _nextNecromancerCommandTick = GameLoop.GameLoopTime + (cast ? 750 : 2_000);
            return cast;

            // A point-blank payload (Billowing Death and its ranks: range 0, radius 350) bursts around the servant, so
            // the servant, not the shade, must stand by the target. It was sent from 1,500 away and hit nothing.
            bool ServantCanReach(GameLiving commandTarget, Spell wrapper)
            {
                Spell payload = SkillBase.GetSpellByID(wrapper.SubSpellID);
                if (payload == null || payload.Range > 0 || payload.Radius <= 0)
                    return true;
                return servant.CurrentRegionID == commandTarget.CurrentRegionID &&
                       servant.IsWithinRadius(commandTarget, Math.Max(100, payload.Radius * 8 / 10));
            }

            bool ServantPayloadNeedsApplication(GameLiving commandTarget, Spell wrapper)
            {
                Spell payload = SkillBase.GetSpellByID(wrapper.SubSpellID);
                if (payload == null)
                    return false;

                if (payload.IsHealing)
                    return commandTarget.HealthPercent < 88;

                return payload.Duration <= 0 || !LivingHasEffect(commandTarget, payload);
            }
        }

        /// <summary>A servant command's line: what its payload does, its damage type, and whether it is single-target,
        /// a targeted area or a burst around the servant.</summary>
        public static string ServantCommandKind(Spell wrapper)
        {
            Spell payload = SkillBase.GetSpellByID(wrapper.SubSpellID);
            if (payload == null)
                return $"wrapper:{wrapper.ID}";
            string shape = payload.Radius <= 0 ? "single" : payload.Range <= 0 ? "pbaoe" : "area";
            return $"{payload.SpellType}/{payload.DamageType}/{shape}";
        }

        /// <summary>Stat, resist, armor and speed debuffs (Shroud of Affliction, Vortex of Anguish and the like).</summary>
        public static bool IsServantDebuff(Spell payload) =>
            payload.SpellType == eSpellType.SpeedDecrease ||
            payload.SpellType.ToString().Contains("Debuff", StringComparison.Ordinal);

        private SpellLine ResolveKnownSpellLine(Spell spell)
        {
            if (spell == null)
                return m_mobSpellLine;
            if (_knownSpellLines.TryGetValue(spell.ID, out SpellLine cached))
                return cached;

            foreach (var tuple in BotBody.GetAllUsableListSpells())
            {
                if (tuple?.Item1 == null || tuple.Item2 == null ||
                    !tuple.Item2.OfType<Spell>().Any(known => known.ID == spell.ID))
                    continue;
                _knownSpellLines[spell.ID] = tuple.Item1;
                return tuple.Item1;
            }

            return m_mobSpellLine;
        }

        protected bool CanCastOffensiveSpell(Spell spell)
        {
            if (spell == null || spell.Level > Body.Level || IsOutclassedDamageSpell(spell) ||
                Body.TargetObject is not GameLiving target || !target.IsAlive ||
                !BardBotCrowdControlPolicy.AllowsOrdinaryOffense((eCharacterClass)BotBody.CharacterClass.ID, spell.SpellType) ||
                !ShamanBotCombatPolicy.AllowsOrdinaryOffense((eCharacterClass)BotBody.CharacterClass.ID, spell) ||
                BotSpellPower.BlocksAttackerRotation(BotBody, spell) ||
                !NeedsOffensiveSpellApplication(target, spell) ||
                Body.GetSkillDisabledDuration(spell) > 0 || Body.Mana < BotBody.PowerCost(spell))
                return false;

            if (spell.CastTime > 0 && spell.Target is eSpellTarget.ENEMY or eSpellTarget.AREA or eSpellTarget.CONE)
            {
                int range = spell.Target == eSpellTarget.AREA && spell.Range <= 0
                    ? Math.Max(1, spell.Radius)
                    : Math.Max(1, spell.CalculateEffectiveRange(Body));
                return Body.IsWithinRadius(target, range);
            }

            return false;
        }

        protected bool CanCastDefensiveSpell(Spell spell)
        {
            if (CompanionFollowPolicy.DeferBuff(BotBody, spell)) return false;
            if (spell == null || spell.IsHarmful || spell.Level > Body.Level ||
                !BotBody.CanAffordConcentration(spell) ||
                BotSongTwistPolicy.IsReservedPulse(BotBody, spell) ||
                Body.Mana < BotBody.PowerCost(spell))
                return false;

            if (spell.CastTime > 0 && Body.IsBeingInterrupted && !spell.Uninterruptible)
                return false;

            if (Body.GetSkillDisabledDuration(spell) > 0)
                return false;

            return true;
        }

        protected virtual bool CheckOffensiveSpells(Spell spell)
        {
            if (spell == null || Body.Mana < BotBody.PowerCost(spell))
                return false;

            if (spell.NeedInstrument && !TryEquipRealInstrument(BotBody, 0))
                return false;

            bool casted = false;

            if (Body.TargetObject is GameLiving living && NeedsOffensiveSpellApplication(living, spell))
            {
                AimGroundSpell(spell, living);
                casted = Body.CastSpell(spell, m_mobSpellLine);
            }

            return casted;
        }

        protected virtual bool CheckInstantDefensiveSpells(Spell spell)
        {
            // 2026-10-29: a NullReferenceException in this method (one in 84 minutes among 650 bots) ended a gamebot's turn in
            // NpcService, which took it out of the world. The stack names the method but not the line (optimized code reports the
            // first one). Its own dereferences are of the brain's body, the bot, the spell, the effect list and, twice in a row,
            // the body's TargetObject, which other threads of the loop change (a target that dies or is taken away between the
            // test and the use). All of them are read once and tested here.
            if (spell == null || Body == null || BotBody == null) return false;
            if (CompanionFollowPolicy.DeferBuff(BotBody, spell)) return false;
            if (spell.Level > Body.Level || Body.Mana < BotBody.PowerCost(spell) ||
                !BotBody.CanAffordConcentration(spell) ||
                BotSongTwistPolicy.IsReservedPulse(BotBody, spell) ||
                spell.HasRecastDelay && Body.GetSkillDisabledDuration(spell) > 0)
                return false;

            bool castSpell = false;

            switch (spell.SpellType)
            {
                case eSpellType.SavageEnduranceHeal:
                    castSpell = SavageBotCombatPolicy.ShouldUseEnduranceHeal(
                        Body.HealthPercent, Body.EndurancePercent);
                    break;

                case eSpellType.SavageCrushResistanceBuff:
                case eSpellType.SavageSlashResistanceBuff:
                case eSpellType.SavageThrustResistanceBuff:
                case eSpellType.SavageCombatSpeedBuff:
                case eSpellType.SavageDPSBuff:
                case eSpellType.SavageParryBuff:
                case eSpellType.SavageEvadeBuff:
                    int activeSavageBuffs = Body.effectListComponent?.GetEffects(eEffect.SavageBuff)
                        ?.Count(effect => effect?.SpellHandler?.Spell != null) ?? 0;
                    // Health-cost buffs only once the Savage is actually at its
                    // target, never while still walking up (a level 1 Savage
                    // arrived half dead), and just one of them below level 10.
                    GameLiving savageTarget = Body.TargetObject as GameLiving;
                    bool atTarget = savageTarget != null && savageTarget.IsAlive &&
                        Body.IsWithinRadius(savageTarget, Body.MeleeAttackRange + 150);
                    if (atTarget &&
                        SavageBotCombatPolicy.ShouldUseBuff(spell.SpellType, Body.HealthPercent, activeSavageBuffs, Body.Level,
                            savageTarget.HealthPercent) &&
                        !LivingHasEffect(Body, spell))
                        castSpell = true;
                    break;

                case eSpellType.SummonHunterPet:
                    // Summons have an effect on the pet, not the caster. An
                    // owner-effect check incorrectly created a new pet every turn.
                    // Owner 2026-11-25: a stealth class on its own keeps no pet while it is hidden (the pet would give it away); the
                    // pet is summoned again after the attack that breaks the stealth.
                    // Owner 2026-11-26: with a bow the pet waits for the first released arrow (or for an enemy on the Hunter in melee).
                    castSpell = Body.ControlledBrain == null &&
                        AutonomousAmbushStealth.MaySummonPet(AutonomousAmbushStealth.IsAmbusher(BotBody), Body.IsStealthed) &&
                        !AutonomousAmbushStealth.BlocksSummon(BotBody);
                    break;

                case eSpellType.CombatHeal:
                case eSpellType.DamageAdd:
                case eSpellType.PaladinArmorFactorBuff:
                case eSpellType.DexterityQuicknessBuff:
                case eSpellType.EnduranceRegenBuff:
                case eSpellType.CombatSpeedBuff:
                case eSpellType.AblativeArmor:
                case eSpellType.Bladeturn:
                case eSpellType.OffensiveProc:
                    if (spell.SpellType == eSpellType.CombatSpeedBuff)
                    {
                        GameObject speedTarget = Body.TargetObject;
                        if (speedTarget != null && !Body.IsWithinRadius(speedTarget, Body.MeleeAttackRange))
                            break;
                    }

                    if (!LivingHasEffect(Body, spell))
                        castSpell = true;
                    break;
            }

            if (castSpell && !spell.IsPulsing && SpellHandler.IsGroupRealmBuff(spell))
            {
                GameLiving missing = FindMissingGroupRealmBuffTarget(spell);
                if (missing == null)
                    return false;
                GameObject oldTarget = Body.TargetObject;
                Body.TargetObject = missing;
                bool cast = CastCoordinatedBuff(spell);
                Body.TargetObject = oldTarget;
                return cast;
            }
            return castSpell && Body.CastSpell(spell, m_mobSpellLine);
        }

        protected virtual bool CheckInstantOffensiveSpells(Spell spell)
        {
            if (spell == null || IsOutclassedDamageSpell(spell) || Body.Mana < BotBody.PowerCost(spell) ||
                !BardBotCrowdControlPolicy.AllowsOrdinaryOffense((eCharacterClass)BotBody.CharacterClass.ID, spell.SpellType) ||
                spell.HasRecastDelay && Body.GetSkillDisabledDuration(spell) > 0)
                return false;

            bool castSpell = false;

            switch (spell.SpellType)
            {
                case eSpellType.DirectDamage:
                case eSpellType.NightshadeNuke:
                case eSpellType.Lifedrain:
                case eSpellType.DexterityDebuff:
                case eSpellType.DexterityQuicknessDebuff:
                case eSpellType.StrengthDebuff:
                case eSpellType.StrengthConstitutionDebuff:
                case eSpellType.CombatSpeedDebuff:
                case eSpellType.DamageOverTime:
                case eSpellType.MeleeDamageDebuff:
                case eSpellType.ArmorAbsorptionDebuff:
                case eSpellType.AllStatsPercentDebuff:
                case eSpellType.CrushSlashThrustDebuff:
                case eSpellType.EffectivenessDebuff:
                case eSpellType.Disease:
                case eSpellType.Stun:
                case eSpellType.Mez:
                case eSpellType.Mesmerize:
                    // A point blank spell (range 0) hits around the caster: the old check wanted the target within range 0,
                    // so these were never cast (issue #17). Two or more monsters in the fight around it, nothing woken or pulled.
                    if (spell.IsPBAoE)
                    {
                        castSpell = InstantPointBlankWorthwhile(spell, Body.TargetObject as GameLiving);
                        break;
                    }
                    GameObject offensiveTarget = Body.TargetObject;
                    if (offensiveTarget is not GameLiving offensiveLiving)
                        break;
                    if (AreaBlastVetoed(spell, offensiveTarget))
                        break;

                    if (!LivingHasEffect(offensiveLiving, spell) && Body.IsWithinRadius(offensiveTarget, spell.Range))
                        castSpell = true;
                    break;
            }

            ECSGameEffect pulseEffect = EffectListService.GetPulseEffectOnTarget(Body, spell);

            if (pulseEffect != null)
                return false;

            if (castSpell)
            {
                return Body.CastSpell(spell, m_mobSpellLine);
            }

            return false;
        }

        /// <summary>The bot is an autonomous gamebot that knows a group speed pulse (the songs and the Warden's chant have their own selectors).</summary>
        private bool KnowsGroupSpeedPulse() => BotBody is { IsAutonomousWorldBot: true, IsPlayerLedGroup: false, IsTemporaryGroupHelper: false } bot &&
            (bot.MiscSpells ?? []).Concat(bot.InstantMiscSpells ?? []).Any(spell => spell != null && spell.SpellType == eSpellType.SpeedEnhancement &&
                spell.IsPulsing && !spell.IsHarmful && spell.Target is eSpellTarget.GROUP && spell.Level <= bot.Level);

        // Owner 2026-12-08: every speed (songs and casters' pulses) is kept on an army's march unless the bot really fights.
        private bool HoldsGroupSpeed(bool traveling) => BotMaintenancePulsePolicy.HoldsSpeed(traveling,
            BotBody != null && AutonomousGroupMarchRoster.FightStopsSpeed(
                AutonomousGroupMarchRoster.IsArmyMarching(BotBody, GameLoop.GameLoopTime), BotBody.InCombat, HasAggro, BotBody.IsAttacking),
            KnowsGroupSpeedPulse());

        private bool IsMaintenanceTraveling() => BotBody is { } bot &&
            (bot.IsMoving || bot.IsReturningAfterRelease || bot.Group?.LivingLeader?.IsMoving == true ||
             bot.PersistentRecord?.Activity?.Contains("travel", StringComparison.OrdinalIgnoreCase) == true ||
             bot.PersistentRecord?.Activity?.Contains("walking", StringComparison.OrdinalIgnoreCase) == true);

        protected bool CheckDefensiveSpells(Spell spell)
        {
            if (spell.SpellType == eSpellType.SpeedEnhancement && spell.IsPulsing && !HoldsGroupSpeed(IsMaintenanceTraveling()))
                return false;
            if (!CanCastDefensiveSpell(spell))
                return false;

            bool casted = false;

            // No pet near an encounter that devours pets (AutonomousPetSupport.PetEaterNear).
            if ((AutonomousPetSupport.IsMainPetSummon(spell.SpellType) || spell.SpellType == eSpellType.SummonMinion) &&
                AutonomousPetSupport.PetEaterNear(Body) != null)
                return false;

            Body.TargetObject = null;

            if (spell.NeedInstrument)
                return false;

            switch (spell.SpellType)
            {
                #region Summon

                case eSpellType.SummonCommander:
                case eSpellType.SummonUnderhill:
                case eSpellType.SummonDruidPet:
                case eSpellType.SummonSimulacrum:
                case eSpellType.SummonSpiritFighter:
                    if (Body.ControlledBrain != null)
                        return false;
                    Body.TargetObject = Body;
                    break;

                case eSpellType.SummonMinion:
                    if (Body.ControlledBrain != null)
                    {
                        IControlledBrain[] icb = Body.ControlledBrain.Body?.ControlledNpcList;
                        // A level-one Bonedancer Returned Commander has no
                        // subordinate array. Treat that as unavailable rather
                        // than aborting the bot's entire think turn. The
                        // autonomous pet policy replaces the commander when a
                        // valid rank becomes known.
                        if (icb == null || icb.Length == 0)
                            break;

                        int numberofpets = 0;

                        for (int i = 0; i < icb.Length; i++)
                        {
                            if (icb[i] != null)
                                numberofpets++;
                        }

                        if (numberofpets >= icb.Length)
                            break;

                        Body.TargetObject = Body;
                    }
                    break;

                #endregion

                #region Buffs

                case eSpellType.SpeedEnhancement when spell.IsPulsing:
                    if (!LivingHasEffect(Body, spell))
                        Body.TargetObject = Body;
                    break;

                case eSpellType.BodySpiritEnergyBuff:
                case eSpellType.HeatColdMatterBuff:
                case eSpellType.SpiritResistBuff:
                case eSpellType.EnergyResistBuff:
                case eSpellType.HeatResistBuff:
                case eSpellType.ColdResistBuff:
                case eSpellType.BodyResistBuff:
                case eSpellType.MatterResistBuff:
                case eSpellType.AllMagicResistBuff:
                case eSpellType.EnduranceRegenBuff:
                case eSpellType.PowerRegenBuff:
                case eSpellType.AblativeArmor:
                case eSpellType.AcuityBuff:
                case eSpellType.AFHitsBuff:
                case eSpellType.ArmorAbsorptionBuff:
                case eSpellType.BaseArmorFactorBuff:
                case eSpellType.SpecArmorFactorBuff:
                case eSpellType.PaladinArmorFactorBuff:
                case eSpellType.Buff:
                case eSpellType.CelerityBuff:
                case eSpellType.ConstitutionBuff:
                case eSpellType.CourageBuff:
                case eSpellType.CrushSlashTrustBuff:
                case eSpellType.DexterityBuff:
                case eSpellType.DexterityQuicknessBuff:
                case eSpellType.EffectivenessBuff:
                case eSpellType.FatigueConsumptionBuff:
                case eSpellType.FlexibleSkillBuff:
                case eSpellType.HasteBuff:
                case eSpellType.HealthRegenBuff:
                case eSpellType.HeroismBuff:
                case eSpellType.KeepDamageBuff:
                case eSpellType.MagicResistBuff:
                case eSpellType.MeleeDamageBuff:
                case eSpellType.MLABSBuff:
                case eSpellType.ParryBuff:
                case eSpellType.PowerHealthEnduranceRegenBuff:
                case eSpellType.StrengthBuff:
                case eSpellType.StrengthConstitutionBuff:
                case eSpellType.SuperiorCourageBuff:
                case eSpellType.ToHitBuff:
                case eSpellType.WeaponSkillBuff:
                case eSpellType.DamageAdd:
                case eSpellType.OffensiveProc:
                case eSpellType.DefensiveProc:
                case eSpellType.DamageShield:
                case eSpellType.SpeedEnhancement when spell.Target == eSpellTarget.PET:
                case eSpellType.CombatSpeedBuff when spell.Duration > 20:
                case eSpellType.CombatSpeedBuff when spell.IsConcentration:
                case eSpellType.MesmerizeDurationBuff when !spell.IsPulsing:
                case eSpellType.Bladeturn when !spell.IsPulsing:
                {
                    if (!BotBody.CanAffordConcentration(spell))
                        break;

                    if (spell.Target == eSpellTarget.REALM && !spell.IsPulsing)
                    {
                        Body.TargetObject = SpellHandler.IsGroupRealmBuff(spell)
                            ? FindMissingGroupRealmBuffTarget(spell)
                            : FindRandomMissingRealmBuffTarget(spell);
                        break;
                    }

                    if (spell.Target == eSpellTarget.PET)
                    {
                        if (spell.SpellType == eSpellType.DamageShield)
                            return false;

                        if (Body.ControlledBrain?.Body != null)
                        {
                            if (!LivingHasEffect(Body.ControlledBrain.Body, spell))
                                Body.TargetObject = Body.ControlledBrain.Body;
                        }

                        break;
                    }

                    if (!LivingHasEffect(Body, spell))
                    {
                        Body.TargetObject = Body;
                        break;
                    }

                    if (Body.Group is Group buffMembers)
                    {
                        if (spell.Target == eSpellTarget.REALM || spell.Target == eSpellTarget.GROUP)
                        {
                            foreach (GameLiving groupMember in buffMembers.GetMembersInTheGroup())
                            {
                                if (groupMember != Body)
                                {
                                    if (!LivingHasEffect(groupMember, spell) && Body.IsWithinRadius(groupMember, spell.Range) && groupMember.IsAlive)
                                    {
                                        Body.TargetObject = groupMember;
                                        break;
                                    }
                                }
                            }
                        }
                    }
                    if (Body.TargetObject == null)
                        Body.TargetObject = FindMissingPartyPetBuffTarget(spell);
                }
                break;

                #endregion

                #region Cures

                case eSpellType.CureDisease:
                    if (Body.IsDiseased)
                    {
                        Body.TargetObject = Body;
                        break;
                    }

                    if (Body.Group is Group diseaseGroup)
                    {
                        foreach (GameLiving groupMember in diseaseGroup.GetMembersInTheGroup())
                        {
                            if (groupMember != Body && groupMember.IsDiseased && Body.IsWithinRadius(groupMember, spell.Range))
                            {
                                Body.TargetObject = groupMember;
                                break;
                            }
                        }
                    }
                    break;

                case eSpellType.CurePoison:
                    if (Body.IsPoisoned)
                    {
                        Body.TargetObject = Body;
                        break;
                    }

                    if (Body.Group is Group poisonGroup)
                    {
                        foreach (GameLiving groupMember in poisonGroup.GetMembersInTheGroup())
                        {
                            if (groupMember != Body && groupMember.IsPoisoned && Body.IsWithinRadius(groupMember, spell.Range))
                            {
                                Body.TargetObject = groupMember;
                                break;
                            }
                        }
                    }
                    break;

                case eSpellType.CureMezz:
                    if (Body.Group is Group mezzGroup)
                    {
                        foreach (GameLiving groupMember in mezzGroup.GetMembersInTheGroup())
                        {
                            if (groupMember != Body && groupMember.IsMezzed && Body.IsWithinRadius(groupMember, spell.Range))
                            {
                                Body.TargetObject = groupMember;
                                break;
                            }
                        }
                    }
                    break;

                #endregion
            }

            if (Body?.TargetObject != null)
            {
                casted = CastCoordinatedBuff(spell);
            }

            return casted;
        }

        bool CheckDefensiveSpells(List<Spell> spells)
        {
            List<(Spell, GameLiving)> spellsToCast = new(spells.Count);

            foreach (Spell spell in spells)
            {
                if (Body.InCombat && (IsMaintainableClassBuff(spell) || BotBuffRules.IsRealmCombatSpeedBuff(spell)))
                    continue;
                // Cast in the fight by TryShortCombatShield, never as upkeep.
                if (IsShortCombatShield(spell))
                    continue;
                // Caster-pet classes, including a Bonedancer's commander tree,
                // maintain their controlled pets through AutonomousPetSupport. The
                // generic defensive selector historically treated PET spells
                // as self buffs, queued the cast, then lost the AI turn when
                // the native target validation rejected it.  Repeating that on
                // every FOLLOW pulse starved formation movement forever after
                // the first successful summon.
                if (BotBody?.CharacterClass != null &&
                    AutonomousPetSupport.OwnsPetUpkeep(
                        (eCharacterClass)BotBody.CharacterClass.ID) &&
                    spell.Target is eSpellTarget.PET or eSpellTarget.CONTROLLED)
                {
                    continue;
                }
                if (CanCastDefensiveSpell(spell, out GameLiving target))
                    spellsToCast.Add((spell, target));
            }

            if (spellsToCast.Count == 0)
                return false;

            GameObject oldTarget = Body.TargetObject;
            (Spell spell, GameLiving target) first = spellsToCast.FirstOrDefault(entry => BotBuffRules.CastsFirst(BotBody.CharacterClass, entry.Item1));
            (Spell spell, GameLiving target) spellToCast = first.spell != null ? first
                : BotBody.IsEndgameCompanion
                ? spellsToCast.OrderByDescending(entry => entry.Item1.Level).ThenByDescending(entry => entry.Item1.ID).First()
                : PickByBuffStep(spellsToCast);
            Body.TargetObject = spellToCast.target;
            bool cast = CastCoordinatedBuff(spellToCast.spell);

            Body.TargetObject = oldTarget;
            return cast;

            bool CanCastDefensiveSpell(Spell spell, out GameLiving target)
            {
                target = null;
                if (CompanionFollowPolicy.DeferBuff(BotBody, spell)) return false;

                if (spell.Level > Body.Level || Body.Mana < BotBody.PowerCost(spell) ||
                    !BotBody.CanAffordConcentration(spell) ||
                    BotSongTwistPolicy.IsReservedPulse(BotBody, spell) ||
                    // The speed the bot holds is not replaced by another helpful pulse out of combat.
                    spell.IsPulsing && !spell.IsHarmful && !spell.IsFocus && spell.SpellType != eSpellType.SpeedEnhancement && HoldsGroupSpeed(false) ||
                    spell.NeedInstrument || (!spell.Uninterruptible && Body.IsBeingInterrupted) ||
                    (spell.HasRecastDelay && Body.GetSkillDisabledDuration(spell) > 0))
                {
                    return false;
                }

                target = FindTargetForDefensiveSpell(spell);
                return target != null;
            }
        }

        /// <summary>The spell of the lowest buff step (BotBuffRules.CastingStep); one at random among the spells of that step.</summary>
        private (Spell spell, GameLiving target) PickByBuffStep(List<(Spell, GameLiving)> candidates)
        {
            var steps = candidates.Select(entry => (entry,
                step: BotBuffRules.CastingStep(BotBody.CharacterClass, entry.Item1, false, LivingHasEffect(Body, entry.Item1)))).ToList();
            int best = steps.Min(item => item.step);
            var chosen = steps.Where(item => item.step == best).Select(item => item.entry).ToList();
            return chosen[Util.Random(chosen.Count - 1)];
        }

        protected virtual GameLiving FindTargetForDefensiveSpell(Spell spell)
        {
            // Do not let the secondary defensive selector undo stationary PBT
            // upkeep by starting caster speed again on the next FOLLOW pulse.
            if (spell.SpellType == eSpellType.SpeedEnhancement && spell.IsPulsing && !HoldsGroupSpeed(IsMaintenanceTraveling()))
                return null;
            // Owner 2026-11-21: the realm attack speed buffs (Theurgist, Shaman, Healer, Druid, Warden, Bard) were never cast: no target was found for them.
            if (spell.Target == eSpellTarget.REALM && !spell.IsPulsing &&
                (SpellHandler.IsGroupRealmBuff(spell) || IsMaintainableClassBuff(spell) || BotBuffRules.IsRealmCombatSpeedBuff(spell)))
                return SpellHandler.IsGroupRealmBuff(spell)
                    ? FindMissingGroupRealmBuffTarget(spell)
                    : FindRandomMissingRealmBuffTarget(spell);
            GameLiving target = null;

            switch (spell.SpellType)
            {
                case eSpellType.SpeedEnhancement when spell.IsPulsing:
                    if (!LivingHasEffect(Body, spell))
                        target = Body;
                    break;

                case eSpellType.BodySpiritEnergyBuff:
                case eSpellType.HeatColdMatterBuff:
                case eSpellType.AblativeArmor:
                case eSpellType.AcuityBuff:
                case eSpellType.AFHitsBuff:
                case eSpellType.ArmorAbsorptionBuff:
                case eSpellType.BaseArmorFactorBuff:
                case eSpellType.SpecArmorFactorBuff:
                case eSpellType.PaladinArmorFactorBuff:
                case eSpellType.Buff:
                case eSpellType.ConstitutionBuff:
                case eSpellType.CourageBuff:
                case eSpellType.CrushSlashTrustBuff:
                case eSpellType.DexterityBuff:
                case eSpellType.DexterityQuicknessBuff:
                case eSpellType.HealthRegenBuff:
                case eSpellType.StrengthBuff:
                case eSpellType.StrengthConstitutionBuff:
                case eSpellType.SuperiorCourageBuff:
                case eSpellType.DamageAdd:
                case eSpellType.OffensiveProc:
                case eSpellType.DefensiveProc:
                case eSpellType.Bladeturn when !spell.IsPulsing:
                    if (!LivingHasEffect(Body, spell))
                    {
                        target = Body;
                        break;
                    }

                    if (Body.Group is Group bodyGroup && (spell.Target == eSpellTarget.REALM || spell.Target == eSpellTarget.GROUP))
                    {
                        foreach (GameLiving groupMember in bodyGroup.GetMembersInTheGroup())
                        {
                            if (groupMember != Body && !LivingHasEffect(groupMember, spell) && Body.IsWithinRadius(groupMember, spell.Range) && groupMember.IsAlive)
                            {
                                target = groupMember;
                                break;
                            }
                        }
                    }
                    if (target == null)
                        target = FindMissingPartyPetBuffTarget(spell);
                    break;
            }

            return target;
        }

        // Mirrors SpellHandler.HasConflictingEffectWith.
        public static bool DotsConflict(Spell spell, Spell existing) =>
            spell.ID == existing.ID ||
            (spell.EffectGroup != 0 || existing.EffectGroup != 0
                ? spell.EffectGroup == existing.EffectGroup
                : spell.SpellType == existing.SpellType);

        public bool LivingHasEffect(GameLiving target, Spell spell)
        {
            if (target == null)
                return true;

            eEffect spellEffect = EffectHelper.GetEffectFromSpell(spell);

            if (spellEffect is eEffect.DirectDamage or eEffect.Pet or eEffect.Unknown)
                return false;

            // "Already has it" also for a buff that would be wasted on the target (acuity for a non-caster): every
            // buff path then leaves that target alone (BotBuffRules).
            if (BotBuffRules.IsWastedOn(target, spell))
                return true;

            ISpellHandler spellHandler = Body.castingComponent.SpellHandler;

            if (spellHandler != null && spellHandler.Spell.ID == spell.ID && spellHandler.Target == target)
                return true;

            ISpellHandler queuedSpellHandler = Body.castingComponent.QueuedSpellHandler;

            if (queuedSpellHandler != null && queuedSpellHandler.Spell.ID == spell.ID && queuedSpellHandler.Target == target)
                return true;

            if (spell.SpellType is eSpellType.OffensiveProc or eSpellType.DefensiveProc)
            {
                List<ECSGameSpellEffect> existingEffects = target.effectListComponent.GetSpellEffects(spellEffect);

                foreach (ECSGameSpellEffect effect in existingEffects)
                {
                    if (effect.SpellHandler.Spell.ID == spell.ID || (spell.EffectGroup > 0 && effect.SpellHandler.Spell.EffectGroup == spell.EffectGroup))
                        return true;
                    // A same-or-higher rank of this proc line already wins
                    // the effect conflict; recasting a lower rank only burns power.
                    if (spell.Group != 0 && effect.SpellHandler.Spell.Group == spell.Group &&
                        effect.SpellHandler.Spell.Level >= spell.Level)
                        return true;
                }

                return false;
            }

            // Every native Savage self-buff intentionally shares eEffect.SavageBuff.
            // A category-only lookup therefore made the first active buff suppress
            // all other DPS, haste, parry, evade, and resistance families.
            if (spellEffect == eEffect.SavageBuff)
                return target.effectListComponent.GetEffects(eEffect.SavageBuff)
                    .Any(effect => SavageBotCombatPolicy.SameBuffFamily(
                        spell, effect?.SpellHandler?.Spell));

            ECSGameEffect pulseEffect = EffectListService.GetPulseEffectOnTarget(target, spell);

            if (pulseEffect != null)
                return true;

            // DoTs from different effect groups stack (Sluaghbinder Rot + Bane), so
            // only a DoT the server would treat as conflicting blocks a new one.
            if (spellEffect == eEffect.DamageOverTime)
                return target.effectListComponent.GetSpellEffects(spellEffect)
                    .Any(effect => effect?.SpellHandler?.Spell is Spell existing && DotsConflict(spell, existing));

            return EffectListService.GetEffectOnTarget(target, spellEffect) != null || HasImmunityEffect(EffectHelper.GetImmunityEffectFromSpell(spell)) || HasImmunityEffect(EffectHelper.GetNpcImmunityEffectFromSpell(spell));

            bool HasImmunityEffect(eEffect immunityEffect)
            {
                return immunityEffect is not eEffect.Unknown && EffectListService.GetEffectOnTarget(target, immunityEffect) != null;
            }
        }

        #endregion

        #region Healing

        private long nextCureTime = 0;

        bool CheckHealSpell(Spell spell)
        {
            return spell != null
                && (!BotBody.IsBeingInterruptedByOther || spell.IsInstantCast)
                && (!spell.HasRecastDelay || BotBody.GetSkillDisabledDuration(spell) <= 0)
                && BotBody.Mana >= BotBody.PowerCost(spell);
        }

        private readonly BotSupportReach _supportReach = new();

        /// <summary>
        /// A group member a heal or buff may be aimed at: this bot, or a member within
        /// 2,500 units in the same region that is not being skipped after a failed approach.
        /// </summary>
        private bool InSupportReach(GameLiving member) =>
            member == Body || member != null && member.CurrentRegion == Body.CurrentRegion &&
            Body.IsWithinRadius(member, BotSupportReach.SupportRadius) &&
            !_supportReach.IsSkipped(member, GameLoop.GameLoopTime);

        // Owner 2026-10-27: a /spawn companion does not walk away from its player to heal or buff a member that is
        // far from the player (in a battleground the Cleric and Friar ran off alone to buff a revived Paladin).
        public const int CompanionSupportLeash = 1_500;

        public static bool LeavesPlayerToSupport(bool temporaryCompanion, bool autonomous, bool playerNear, int targetToPlayer) =>
            temporaryCompanion && !autonomous && playerNear && targetToPlayer > CompanionSupportLeash;

        private bool LeavesPlayerToSupport(GameLiving target) =>
            AssistedPlayer is { IsAlive: true } player && LeavesPlayerToSupport(BotBody?.IsTemporaryGroupHelper == true,
                BotBody?.IsAutonomousWorldBot == true, player.CurrentRegionID == Body.CurrentRegionID,
                player.CurrentRegionID == target.CurrentRegionID ? (int)player.GetDistanceTo(target) : int.MaxValue);

        /// <summary>
        /// Walks toward a group member that is out of range of a heal or buff. False once the
        /// walk has made no progress for 12 seconds (that member is then skipped for 30).
        /// </summary>
        private bool ApproachSupportTarget(GameLiving target)
        {
            if (target == null || target == Body || !InSupportReach(target) || LeavesPlayerToSupport(target) ||
                !_supportReach.KeepApproaching(target, Body.GetDistanceTo(target), GameLoop.GameLoopTime))
                return false;
            BotBody.WalkTo(new Point3D(target.X, target.Y, target.Z), BotBody.MaxSpeed);
            return true;
        }

        /// <summary>
        /// Owner 2026-11-14: the cure of a mezz can sit on a line that has no heal (a Minstrel's Focusing Chant, a Sorcerer's Clear Mind). The
        /// cure spells are kept apart from the heals, so a class with only that cure had no heal spells and never reached the cure
        /// pass of <see cref="CheckHeals"/>. A bot with a heal or a mezz cure runs it (the disease and poison cures sit on heal lines).
        /// </summary>
        public static bool HasHealOrMezzCure(bool canCastHealSpells, bool hasMezzCure) => canCastHealSpells || hasMezzCure;

        /// <summary>Owner 2026-11-23: a player-led healer (companion or invited persistent bot) ranks every
        /// human player before non-players and heals the worst-off player first. Autonomous RvR groups keep
        /// the plain lowest-health rule.</summary>
        private bool PrefersHealTarget(GameLiving candidate, GameLiving current)
        {
            if (BotBody.IsTemporaryGroupHelper)
                return TemporaryCompanionPetHealing.PreferHealingTarget(BotBody, candidate, current);
            if (BotBody.IsPlayerLedGroup)
                return BotGroupSupport.PreferPlayerFirst(candidate, current);
            // Owner 2026-12-15 (BossFightTactics): a main healer against an epic boss heals the tanks first.
            return PrefersPatient(candidate, current, BossFightTanksFirst);
        }

        /// <summary>Owner 2026-11-23: player-led groups cure every player before non-players, worst
        /// health first. Other groups put players first but leave the rest in their old order, so
        /// autonomous RvR (no players) is untouched.</summary>
        private IEnumerable<GameLiving> CureOrder(IEnumerable<GameLiving> members) =>
            BotBody.IsPlayerLedGroup
                ? BotGroupSupport.PlayerFirstByHealth(members)
                : members.OrderBy(member => member is GamePlayer ? 0 : 1);

        // Owner 2026-12-14 (BossFightMode): the boss this healer fights, looked up at most every two seconds, and what it held back.
        private GameNPC _bossFight;
        private long _bossFightCheckedUntil;
        private long _lastBossInstantHealTick;
        private long _nextBossHealLog;
        private int _bossHeldInstant, _bossHeldOutside, _bossHeldBig;

        private GameNPC BossFight()
        {
            long now = GameLoop.GameLoopTime;
            if (now >= _bossFightCheckedUntil)
            {
                _bossFight = BossFightMode.BossNear(Body);
                _bossFightCheckedUntil = now + 2_000;
            }
            return _bossFight is { IsAlive: true } ? _bossFight : null;
        }

        /// <param name="topUp">Owner 2026-11-17: a support healer standing with a quiet party heals everyone below 99% (not 65%).</param>
        public bool CheckHeals(bool topUp = false)
        {
            const byte ManaThreshold = 90;
            const long CureDelay = 5000;

            if (AlreadyCheckedHeals || (!HasHealOrMezzCure(Body.CanCastHealSpells, BotBody.CureMezz != null) && !(Body.Group != null && BotBody.ResurrectionSpell != null)) || Body.IsStunned || Body.IsMezzed || Body.IsSilenced)
                return false;

            AlreadyCheckedHeals = true;
            int needsHealBelow = topUp ? BotHealerStation.TopUpBelowPercent : 65;
            int hurtBelow = topUp ? BotHealerStation.TopUpBelowPercent : 90;

            // The first heal after someone gets hurt waits a moment (BotReactionDelay.Heal); a resurrection does not.
            bool hurt = Body.HealthPercent < hurtBelow || Body.Group is Group hurtGroup && hurtGroup.GetMembersInTheGroup()
                .Any(member => member.IsAlive && member.HealthPercent < hurtBelow && InSupportReach(member));
            if (!hurt)
                _reactionHurtSeen = false;
            else if (!_reactionHurtSeen)
            {
                _reactionHurtSeen = true;
                _healReadyAt = GameLoop.GameLoopTime + BotReactionDelay.Next(BotReactionDelay.Heal);
            }

            // Owner 2026-11-29: heals first. A living member (or the healer itself) below the heal
            // threshold is healed before a new resurrection starts. An already-started resurrection
            // is never cancelled by a heal: only an instant heal may go off during it. A class that
            // cannot heal is not held back by the rule.
            bool healFirst = Body.CanCastHealSpells && SomeoneNeedsHealing();
            bool resurrecting = Body.IsCasting &&
                Body.castingComponent?.SpellHandler?.Spell?.SpellType == eSpellType.Resurrect;
            if (resurrecting)
            {
                // The raise is not cancelled by a heal (owner 2026-11-29); only native damage or
                // crowd control interrupts it. An instant heal may still go off without stopping it.
                if (healFirst)
                    TryInstantHealDuringResurrection();
                return true;
            }
            if (!healFirst && TryResurrectGroupMember())
                return true;
            if (!healFirst && TryResurrectSiegeComrade())
                return true;

            if (!HasHealOrMezzCure(Body.CanCastHealSpells, BotBody.CureMezz != null)) return false;

            if (hurt && BotReactionDelay.StillReacting(GameLoop.GameLoopTime, _healReadyAt))
                return false;

            // Check if we can cast any instant heals
            bool canCastInstantHeal = CheckHealSpell(BotBody.HealInstant);
            bool canCastInstantGroupHeal = CheckHealSpell(BotBody.HealInstantGroup);

            if ((BotBody.IsBeingInterruptedByOther || _healsInstantOnly) && !canCastInstantHeal && !canCastInstantGroupHeal)
                return false;

            bool isCastingHeal = BotBody.IsCasting && BotBody.castingComponent.SpellHandler.Spell.IsHealing &&
                !BotSongTwistPolicy.HasMobileSongCast(BotBody);

            if (isCastingHeal && !canCastInstantHeal && !canCastInstantGroupHeal)
                return true;

            // Working variables
            int amountToHeal = 0;
            int numEmergency = 0;
            int numNeedHealing = 0;
            Spell spellToCast = null;
            GameLiving spellTarget = null;
            bool startedCasting = false;

            // Check group health
            if (Body.Group is Group bodyGroup)
            {
                foreach (GameLiving member in bodyGroup.GetMembersInTheGroup())
                {
                    if (!member.IsAlive || !InSupportReach(member))
                        continue;

                    int deficit = member.MaxHealth - member.Health;

                    if (deficit > 0)
                    {
                        amountToHeal += deficit;

                        if (member.HealthPercent < needsHealBelow)
                        {
                            numNeedHealing++;

                            if (member.HealthPercent < 40)
                                numEmergency++;

                            if (PrefersHealTarget(member, spellTarget))
                                spellTarget = member;
                        }
                        else if (IsHealer && member.HealthPercent < 80)
                        {
                            numNeedHealing++;

                            if (PrefersHealTarget(member, spellTarget))
                                spellTarget = member;
                        }
                    }
                }

                // A temporary companion treats the exact player-led party's
                // pets as party-adjacent heal targets. Attached pets are walked as a
                // bounded tree; the local-radius pass also finds Theurgist and
                // Animist field pets which native code intentionally leaves
                // outside ControlledBrain. Ownership must resolve to the player
                // or an exact-group temporary companion.
                if (BotBody.IsTemporaryGroupHelper)
                {
                    int fieldPetRange = new[]
                    {
                        BotBody.HealInstant, BotBody.HealBig, BotBody.HealEfficient,
                        BotBody.HealOverTime, BotBody.HealGroup, BotBody.HealInstantGroup
                    }.Where(spell => spell != null)
                     .Select(spell => BotBody.castingComponent.CalculateSpellRange(spell))
                     .DefaultIfEmpty(0).Max();

                    foreach (GameNPC playerPet in TemporaryCompanionPetHealing.TriageTargets(BotBody, fieldPetRange))
                    {
                        int deficit = playerPet.MaxHealth - playerPet.Health;
                        if (deficit <= 0)
                            continue;

                        amountToHeal += deficit;
                        if (playerPet.HealthPercent < 65)
                        {
                            numNeedHealing++;
                            if (playerPet.HealthPercent < 40)
                                numEmergency++;
                            if (TemporaryCompanionPetHealing.PreferHealingTarget(BotBody, playerPet, spellTarget))
                                spellTarget = playerPet;
                        }
                        else if (IsHealer && playerPet.HealthPercent < 80)
                        {
                            numNeedHealing++;
                            if (TemporaryCompanionPetHealing.PreferHealingTarget(BotBody, playerPet, spellTarget))
                                spellTarget = playerPet;
                        }
                    }
                }

                // Owner 2026-11-23: the old "always heal the player leader" override is gone.
                // PrefersHealTarget already ranks every player before non-players and heals
                // the worst-off player first, for companions and invited persistent bots alike.

                // A real relic carrier remains fully governed by native relic
                // rules.  For an allied group member in a legal heal range,
                // however, keeping that carrier alive takes precedence over
                // ordinary group triage.
                GameLiving relicCarrier = RelicMgr.GetRelics()
                    .Select(relic => relic?.CurrentCarrier)
                    .FirstOrDefault(carrier => carrier?.IsAlive == true && carrier.Realm == BotBody.Realm &&
                                               (Body.Group?.IsInTheGroup(carrier) == true || BotBody.IsAutonomousWorldBot &&
                                                AutonomousObjectiveAssignments.Is(BotBody, eAutonomousObjectiveKind.RvR)) && CanHealRelicCarrier(carrier));
                if (relicCarrier != null && relicCarrier.HealthPercent < 100 &&
                    (!BotBody.IsTemporaryGroupHelper ||
                     TemporaryCompanionPetHealing.PreferHealingTarget(BotBody, relicCarrier, spellTarget)))
                {
                    spellTarget = relicCarrier;
                    // A 80-99% carrier may not have met ordinary triage's
                    // threshold, so make the existing non-emergency spell
                    // selection operational without inventing extra deficit or
                    // altering its real emergency threshold.
                    numNeedHealing = Math.Max(1, numNeedHealing);
                }
            }
            else
            {
                amountToHeal = BotBody.MaxHealth - BotBody.Health;

                if (amountToHeal > 0)
                {
                    spellTarget = BotBody;

                    // Owner 2026-11-29: the same threshold SomeoneNeedsHealing uses, also without a
                    // group. A healer between 65% and 79% otherwise waits for a heal that never comes
                    // and does not start a resurrection either.
                    if (BotBody.HealthPercent < (IsHealer ? 80 : 65))
                    {
                        numNeedHealing = 1;

                        if (BotBody.HealthPercent < 40)
                            numEmergency = 1;
                    }
                }
            }

            // Owner 2026-12-15 (BossFightTactics): the members of the healer's own group who need healing, for the group heal.
            int groupPatients = numNeedHealing;

            // RvR support uses ordinary, range/LOS-checked single-target heals.
            // This does not extend PvE/companion triage to unrelated NPCs.
            if (BotBody.IsAutonomousWorldBot && AutonomousObjectiveAssignments.Is(BotBody, eAutonomousObjectiveKind.RvR))
            {
                GameLiving support = RelicMgr.GetRelics().Select(relic => relic.CurrentCarrier)
                    .Concat(Body.GetNPCsInRadius(2000).OfType<DOL.GS.Keeps.GameKeepGuard>().Cast<GameLiving>())
                    .Where(living => living?.IsAlive == true && living.Realm == Body.Realm && living.HealthPercent < 85 &&
                        living.CurrentRegion == Body.CurrentRegion && CanHealRelicCarrier(living) &&
                        PathfindingProvider.Instance.HasLineOfSight(Body.CurrentZone, new(Body.X, Body.Y, Body.Z),
                            new(living.X, living.Y, living.Z), PathfindingProvider.Instance.DefaultFilters))
                    .OrderBy(living => GameRelic.IsPlayerCarryingRelic(living) ? 0 : living is DOL.GS.Keeps.GuardLord ? 1 : 2)
                    .ThenBy(living => living.HealthPercent).FirstOrDefault();
                if (support != null && (spellTarget == null || spellTarget.HealthPercent >= 40 || support.HealthPercent < spellTarget.HealthPercent))
                {
                    spellTarget = support;
                    amountToHeal = Math.Max(amountToHeal, support.MaxHealth - support.Health);
                    numNeedHealing = Math.Max(1, numNeedHealing);
                    if (support.HealthPercent < 40) numEmergency = Math.Max(1, numEmergency);
                }
            }

            // Owner 2026-12-14 (BossFightMode): against a long boss the healer spares its mana: the army outside its group
            // below 60% (not 80%), nothing outside its group below 25% mana, instants rarer, no big heal below 50% mana.
            GameNPC boss = BossFight();
            bool bossFight = boss != null;
            int outsideBelow = BossFightMode.OutsideGroupHealBelow(bossFight);
            bool ownGroupOnly = BossFightMode.OwnGroupOnly(bossFight, BotBody.ManaPercent);
            bool tanksFirst = bossFight && IsMainHealerClass;
            if (AutonomousRealmRaid.HasSharedSupport(BotBody))
            {
                // Lowest-health raid member or pet in range, without sorting the whole roster.
                GameLiving raidPatient = null;
                foreach (GameLiving m in AutonomousRealmRaid.SupportMembers(BotBody))
                    if (m != null && m.IsAlive && m.CurrentRegionID == Body.CurrentRegionID && m.HealthPercent < outsideBelow &&
                        Body.IsWithinRadius(m, 1800) && PrefersPatient(m, raidPatient, tanksFirst))
                        raidPatient = m;
                foreach (GameLiving m in AutonomousRealmRaid.SupportPets(BotBody, 1800))
                    if (m.HealthPercent < outsideBelow && PrefersPatient(m, raidPatient, tanksFirst))
                        raidPatient = m;
                bool outsideGroup = raidPatient != null && raidPatient != Body && Body.Group?.IsInTheGroup(raidPatient) != true;
                if (raidPatient != null && ownGroupOnly && outsideGroup)
                {
                    _bossHeldOutside++;
                    raidPatient = null;
                }
                if (raidPatient != null && PrefersPatient(raidPatient, spellTarget, tanksFirst))
                {
                    spellTarget = raidPatient;
                    numNeedHealing = Math.Max(1, numNeedHealing);
                    if (raidPatient.HealthPercent < 40) numEmergency = Math.Max(1, numEmergency);
                }
            }

            bool instantAllowed = BossFightMode.InstantHealAllowed(bossFight, spellTarget?.HealthPercent ?? 100,
                GameLoop.GameLoopTime, _lastBossInstantHealTick);
            bool bigHealAllowed = BossFightMode.BigHealAllowed(bossFight, BotBody.ManaPercent);

            // Emergency heal
            if (numEmergency > 0)
            {
                if ((canCastInstantHeal || canCastInstantGroupHeal) && !instantAllowed)
                    _bossHeldInstant++;
                if (canCastInstantHeal && instantAllowed)
                    spellToCast = BotBody.HealInstant;
                else if (canCastInstantGroupHeal && instantAllowed)
                    spellToCast = BotBody.HealInstantGroup;
                else if (!isCastingHeal)
                {
                    if (CheckHealSpell(BotBody.HealBig) && !bigHealAllowed)
                        _bossHeldBig++;
                    if (CheckHealSpell(BotBody.HealBig) && bigHealAllowed)
                        spellToCast = BotBody.HealBig;
                    else if (CheckHealSpell(BotBody.HealEfficient))
                        spellToCast = BotBody.HealEfficient;
                    else if (CheckHealSpell(BotBody.HealGroup))
                        spellToCast = BotBody.HealGroup;
                }
            }

            // Cure Mezz/Disease/Poison. A heal or cure already being cast is not replaced:
            // the mez cure has no recast gate, so with an instant heal ready it used to be
            // stopped and restarted every think and never finished (owner 2026-11-28).
            if (spellToCast == null && BotHealerStation.MayPickCure(isCastingHeal))
            {
                Group cureGroup = Body.Group; // read once: the group can disband between two reads
                if (cureGroup != null)
                {
                    foreach (GameLiving member in CureOrder(cureGroup.GetMembersInTheGroup()))
                    {
                        if (member.IsMezzed && member != Body && InSupportReach(member) && CheckHealSpell(BotBody.CureMezz))
                        {
                            spellToCast = BotBody.CureMezz;
                            spellTarget = member;
                            break;
                        }
                    }

                    if (spellToCast == null && nextCureTime < GameLoop.GameLoopTime)
                    {
                        foreach (GameLiving member in CureOrder(cureGroup.GetMembersInTheGroup()))
                        {
                            if (!InSupportReach(member))
                                continue;
                            if (member.IsDiseased)
                            {
                                if (CheckHealSpell(BotBody.CureDisease))
                                {
                                    spellToCast = BotBody.CureDisease;
                                    spellTarget = member;
                                    break;
                                }
                                else if (CheckHealSpell(BotBody.CureDiseaseGroup))
                                {
                                    spellToCast = BotBody.CureDiseaseGroup;
                                    spellTarget = member;
                                    break;
                                }
                            }

                            if (member.IsPoisoned)
                            {
                                if (CheckHealSpell(BotBody.CurePoison))
                                {
                                    spellToCast = BotBody.CurePoison;
                                    spellTarget = member;
                                    break;
                                }
                                else if (CheckHealSpell(BotBody.CurePoisonGroup))
                                {
                                    spellToCast = BotBody.CurePoisonGroup;
                                    spellTarget = member;
                                    break;
                                }
                            }
                        }
                    }
                }
                else
                {
                    if (BotBody.IsDiseased && nextCureTime < GameLoop.GameLoopTime && CheckHealSpell(BotBody.CureDisease))
                    {
                        spellToCast = BotBody.CureDisease;
                        spellTarget = BotBody;
                    }
                    else if (BotBody.IsPoisoned && nextCureTime < GameLoop.GameLoopTime && CheckHealSpell(BotBody.CurePoison))
                    {
                        spellToCast = BotBody.CurePoison;
                        spellTarget = BotBody;
                    }
                }
            }

            // Non-emergency heal (owner 2026-12-14: none with the last quarter of the mana in a boss fight)
            if (spellToCast == null && numNeedHealing > 0 && !(ownGroupOnly && numEmergency == 0))
            {
                if (!BotBody.IsCasting || (numEmergency > 0 && !isCastingHeal))
                {
                    if (CheckHealSpell(BotBody.HealOverTime) && !LivingHasEffect(spellTarget, BotBody.HealOverTime))
                        spellToCast = BotBody.HealOverTime;
                    else if (BotBody.ManaPercent >= ManaThreshold && CheckHealSpell(BotBody.HealBig)
                        && (spellTarget.MaxHealth - spellTarget.Health) >= GameBot.HealAmount(BotBody.HealBig, spellTarget))
                        spellToCast = BotBody.HealBig;
                    else if (CheckHealSpell(BotBody.HealEfficient))
                        spellToCast = BotBody.HealEfficient;
                    else if (CheckHealSpell(BotBody.HealGroup))
                        spellToCast = BotBody.HealGroup;
                }
            }

            // Owner 2026-12-15 (BossFightTactics): a main healer against an epic boss spends the least mana that heals the wound.
            if (tanksFirst && !isCastingHeal)
                spellToCast = BossFightHeal(spellToCast, spellTarget, groupPatients, instantAllowed, bigHealAllowed, numEmergency > 0);

            // Cast the selected spell
            if (BotBody.IsAutonomousWorldBot && (AutonomousObjectiveAssignments.Is(BotBody, eAutonomousObjectiveKind.RvR) || AutonomousRealmRaid.GetView(BotBody.Group) != null) &&
                spellTarget != null && spellTarget != Body && Body.Group?.IsInTheGroup(spellTarget) != true &&
                (spellToCast == BotBody.HealGroup || spellToCast == BotBody.HealInstantGroup))
                spellToCast = CheckHealSpell(BotBody.HealBig) ? BotBody.HealBig :
                    CheckHealSpell(BotBody.HealEfficient) ? BotBody.HealEfficient :
                    CheckHealSpell(BotBody.HealInstant) ? BotBody.HealInstant : null;
            if (spellToCast != null && spellTarget != null)
            {
                // Owner 2026-12-15 (BossFightTactics): against an epic boss every healer reserves its patient, in any group and for
                // every heal; a main healer's reservation puts the tanks first.
                spellTarget = BotGroupSupport.ReserveHeal(BotBody, spellToCast, spellTarget, topUp, bossFight,
                    tanksFirst ? IsTankPatient : (Func<GameLiving, bool>)null, out bool coveredByAnother);
                if (bossFight && coveredByAnother)
                    _bossHealsCast.CoveredSkipped++;
                if (spellTarget == null) return isCastingHeal;
                if (!BotBody.IsWithinRadius(spellTarget, BotBody.castingComponent.CalculateSpellRange(spellToCast)))
                {
                    // Walk into range; give up on a member it cannot get closer to.
                    return ApproachSupportTarget(spellTarget) || isCastingHeal;
                }
                _supportReach.Reached(spellTarget);

                if (!spellToCast.IsInstantCast)
                {
                    if (BotBody.IsCasting)
                        BotBody.StopCurrentSpellcast();
                    else if (BotBody.IsAttacking)
                        BotBody.StopAttack();
                }

                GameObject oldTarget = BotBody.TargetObject;
                BotBody.TargetObject = spellTarget;
                startedCasting = BotBody.CastSpell(spellToCast, m_mobSpellLine, false);

                if (!startedCasting)
                {
                    BotGroupSupport.CancelHeal(BotBody);
                    BotBody.TargetObject = oldTarget;
                }
                else
                {
                    if (bossFight)
                        CountBossHeal(spellToCast, spellTarget);
                    // A quiet-party top-up used to be invisible in the logs: the healer
                    // simply stood still. One line per cast makes the behavior checkable.
                    if (topUp)
                        log.Info($"AUTONOMOUS_PARTY_TOP_UP healer=\"{BotBody.Name}\" target=\"{spellTarget.Name}\" " +
                                 $"spell=\"{spellToCast.Name}\" health={spellTarget.HealthPercent}% region={BotBody.CurrentRegionID}");
                    if (spellToCast.IsInstantCast)
                    {
                        BotBody.TargetObject = oldTarget;
                        startedCasting = false;
                        if (bossFight && (spellToCast == BotBody.HealInstant || spellToCast == BotBody.HealInstantGroup))
                            _lastBossInstantHealTick = GameLoop.GameLoopTime;
                    }
                    else if (spellToCast.SpellType == eSpellType.CureDisease || spellToCast.SpellType == eSpellType.CurePoison)
                        nextCureTime = GameLoop.GameLoopTime + CureDelay;
                }
            }

            if (bossFight && GameLoop.GameLoopTime >= _nextBossHealLog)
            {
                _nextBossHealLog = GameLoop.GameLoopTime + BossFightMode.HealLogIntervalMilliseconds;
                BossFightMode.LogHeal(BotBody, boss, _bossHeldInstant, _bossHeldOutside, _bossHeldBig, _bossHealsCast);
                _bossHeldInstant = _bossHeldOutside = _bossHeldBig = 0;
                _bossHealsCast.Clear();
            }

            return startedCasting || isCastingHeal;
        }

        private bool CanHealRelicCarrier(GameLiving carrier)
        {
            Spell[] heals = [BotBody.HealInstant, BotBody.HealBig, BotBody.HealEfficient, BotBody.HealOverTime];
            return heals.Any(spell => spell != null && BotBody.IsWithinRadius(carrier, BotBody.castingComponent.CalculateSpellRange(spell)));
        }

        private long _nextCompanionResurrectionTick;

        private bool TryResurrectCompanionOwner()
        {
            GameBot bot = BotBody;
            if (bot?.IsTemporaryGroupHelper != true) return false;
            GamePlayer owner = bot.Owner;
            Spell resurrection = bot.ResurrectionSpell;
            if (owner == null || owner.IsAlive || resurrection == null || owner.ObjectState != GameObject.eObjectState.Active ||
                owner.CurrentRegionID != bot.CurrentRegionID ||
                !TemporaryCompanionRecovery.CanPrioritizeOwnerResurrection(true, bot.IsAlive, owner.IsAlive,
                    bot.Group != null && bot.Group == owner.Group && bot.Group.IsInTheGroup(bot) && bot.Group.IsInTheGroup(owner),
                    bot.PlayerGroupLeader == owner, resurrection != null && resurrection.Level <= bot.Level,
                    TemporaryCompanionRecovery.HasPartyCombat(bot)))
                return false;

            if (bot.IsCasting) return true;
            if (bot.IsCrowdControlled || bot.IsSilenced) return false;
            if (GameLoop.GameLoopTime < _nextCompanionResurrectionTick) return true;
            _nextCompanionResurrectionTick = GameLoop.GameLoopTime + 2000;
            // Use the native resurrection cost for this corpse, not the generic
            // spell.Power field (resurrection overrides its power calculation).
            var handler = ScriptMgr.CreateSpellHandler(bot, resurrection, m_mobSpellLine);
            if (handler == null) return false;
            int requiredPower = Math.Max(bot.PowerCost(resurrection), handler.PowerCost(owner));
            if (bot.Mana < requiredPower)
            {
                bot.BeginTemporaryCompanionRest();
                return true;
            }
            if (owner.TempProperties.GetProperty<GameLiving>("RESURRECT_CASTER") != null)
                return true; // The normal accept/decline prompt is already open.
            bot.WakeRecoveryRest();
            if (!CheckHealSpell(resurrection)) return true;
            // Owner 2026-11-29: heals first, also on this early companion path. A living member
            // (or the companion itself) below the heal threshold is healed before the owner's
            // raise; the raise resumes on a later turn once nobody needs healing.
            if (bot.CanCastHealSpells && SomeoneNeedsHealing())
            {
                CheckHeals();
                return true;
            }
            return TryResurrectGroupMember();
        }

        private long _nextResurrectionBlockReportTick;

        // Resurrection outranks chant and song upkeep. A Paladin's chant (or a
        // bard's song) was queued early in the think; the resurrection later in
        // the same think was then refused because a cast was already pending
        // (31 Paladin "cast refused" reports in one evening run, Albion holding
        // 570 of 950 resurrection timeouts). Upkeep resumes once nobody waits.
        private bool HasResurrectionDuty()
        {
            GameBot bot = BotBody;
            Spell resurrection = bot?.ResurrectionSpell;
            if (resurrection == null || bot.Group == null || !bot.IsAlive)
                return false;
            int range = bot.castingComponent.CalculateSpellRange(resurrection);
            bool corpseWaiting = bot.Group.GetMembersInTheGroup().Any(member => member != bot && !member.IsAlive &&
                member.ObjectState == GameObject.eObjectState.Active && member.CurrentRegionID == bot.CurrentRegionID &&
                bot.IsWithinRadius(member, range) && member.TempProperties.GetProperty<GameLiving>("RESURRECT_CASTER") == null);
            return BotGroupSupport.ResurrectionOutranksUpkeep(true, true, bot.Mana >= bot.PowerCost(resurrection), corpseWaiting);
        }

        // Diagnostic for failed group resurrections (an in-range resurrector stood idle
        // for the whole corpse wait in hundreds of cases). At most one line per bot per
        // minute, and only while a dead group member is actually within spell range.
        private void ReportResurrectionBlock(Spell resurrection, string reason, GameLiving corpse = null)
        {
            Group reportGroup = Body.Group;
            if (reportGroup == null || !BotBody.IsAutonomousWorldBot || GameLoop.GameLoopTime < _nextResurrectionBlockReportTick)
                return;
            int range = BotBody.castingComponent.CalculateSpellRange(resurrection);
            corpse ??= reportGroup.GetMembersInTheGroup().FirstOrDefault(member => member != Body && !member.IsAlive &&
                member.ObjectState == GameObject.eObjectState.Active && member.CurrentRegionID == Body.CurrentRegionID &&
                Body.IsWithinRadius(member, range));
            if (corpse == null)
                return;
            reason ??= BotGroupSupport.DescribeResurrectionBlock(BotBody, resurrection, corpse);
            if (!BotGroupSupport.IsReportableResurrectionBlock(reason))
                return;
            _nextResurrectionBlockReportTick = GameLoop.GameLoopTime + 60_000;
            log.Info($"AUTONOMOUS_RESURRECTION_BLOCKED bot=\"{BotBody.Name}\" class=\"{BotBody.ClassName}\" corpse=\"{corpse.Name}\" " +
                     $"distance={Body.GetDistanceTo(corpse)} spell=\"{resurrection.Name}\" mana={BotBody.Mana}/{BotBody.MaxMana} " +
                     $"inCombat={Body.InCombat} reason=\"{reason}\"");
        }

        private long _nextSiegeRaiseScanTick;

        /// <summary>
        /// A siege attacker's healer raises fallen realm-mates near it, not only its own party (AutonomousSiegeResurrection).
        /// Out of combat only, as players raised between waves; one corpse per healer at a time.
        /// </summary>
        private bool TryResurrectSiegeComrade()
        {
            Spell resurrection = BotBody.ResurrectionSpell;
            long now = GameLoop.GameLoopTime;
            // In the battle too, as players raised from the back line: only while nothing has hit the healer for a few
            // seconds and no enemy stands by the corpse. Out of combat only, no siege corpse was ever raised (run 22: 48
            // Midgard dead at Dun Dagda, none raised, each waiting for a raise before walking back from its muster).
            bool fighting = Body.InCombat;
            if (resurrection == null || now < _nextSiegeRaiseScanTick || Body.IsCasting)
                return false;
            _nextSiegeRaiseScanTick = now + 3_000;
            // An RvR healer of the realm that is not in the siege army itself (a roaming group at the battle) raises the
            // army's dead too, as any realm-mate would (run 27: 20-100 such checks per 5 minutes with dead beside them).
            if (!AutonomousSiegeResurrection.IsSiegeAttacker(BotBody) &&
                !((AutonomousObjectiveAssignments.Is(BotBody, eAutonomousObjectiveKind.RvR) || AutonomousSiegeResurrection.InBattleground(BotBody)) &&
                  AutonomousSiegeResurrection.HasFallenComradeNear(BotBody)))
            {
                _nextSiegeRaiseScanTick = now + 15_000;
                return false;
            }
            if (fighting && now - Body.LastAttackedByEnemyTick < AutonomousSiegeResurrection.QuietMilliseconds)
            {
                AutonomousSiegeResurrection.Note(AutonomousSiegeResurrection.Check.UnderAttack);
                return false;
            }
            if (!AutonomousSiegeResurrection.CanRaise(BotBody) || !CheckHealSpell(resurrection) || BotBody.IsBeingInterrupted)
            {
                AutonomousSiegeResurrection.Note(AutonomousSiegeResurrection.Check.CannotCast);
                return false;
            }
            GameLiving corpse = AutonomousSiegeResurrection.ClaimCorpse(BotBody, fighting, out bool enemyBlocked, Body.Group);
            AutonomousSiegeResurrection.Note(corpse != null ? AutonomousSiegeResurrection.Check.Corpse :
                enemyBlocked ? AutonomousSiegeResurrection.Check.EnemyByCorpse : AutonomousSiegeResurrection.Check.NoCorpse);
            if (corpse == null)
                return false;
            int range = BotBody.castingComponent.CalculateSpellRange(resurrection);
            if (!BotBody.IsWithinRadius(corpse, range) || !BotGroupSupport.HasCorpseLineOfSight(BotBody, corpse))
            {
                Vector3 current = new(BotBody.X, BotBody.Y, BotBody.Z);
                Vector3 desired = new(corpse.X, corpse.Y, corpse.Z);
                AutonomousThreatAwarePathing.SafeStep step = AutonomousThreatAwarePathing.ChooseStep(BotBody, current, desired, 900);
                BotBody.PathTo(step.Position, BotBody.MaxSpeed);
                return true;
            }
            GameObject previous = BotBody.TargetObject;
            BotBody.attackComponent.StopAttack();
            BotBody.StopFollowing();
            BotBody.StopMoving();
            BotBody.TargetObject = corpse;
            if (BotBody.CastSpell(resurrection, m_mobSpellLine, false))
            {
                log.Info($"AUTONOMOUS_SIEGE_RESURRECTION healer=\"{BotBody.Name}\" corpse=\"{corpse.Name}\" realm={BotBody.Realm} " +
                         $"region={BotBody.CurrentRegionID} at={BotBody.X},{BotBody.Y},{BotBody.Z}");
                return true;
            }
            BotBody.TargetObject = previous;
            return false;
        }

        private bool TryResurrectGroupMember()
        {
            Spell resurrection = BotBody.ResurrectionSpell;
            if (Body.Group != null)
            {
                if (Body.IsCasting && Body.castingComponent.SpellHandler?.Spell?.SpellType == eSpellType.Resurrect)
                {
                    GameLiving castCorpse = Body.castingComponent.SpellHandler.Target;
                    // An army raise of a realm-mate outside the party is not a group raise;
                    // let it finish unless native damage interrupts it.
                    if (!BotGroupSupport.IsGroupResurrectionTarget(Body.Group, castCorpse))
                        return true;
                    return BotGroupSupport.ContinueResurrection(BotBody);
                }
                if (resurrection == null) return false;
                if (Body.IsCasting || !CheckHealSpell(resurrection))
                {
                    ReportResurrectionBlock(resurrection, Body.IsCasting ? BotGroupSupport.BlockCasting :
                        BotBody.Mana < BotBody.PowerCost(resurrection) ? $"{BotGroupSupport.BlockNoPower} to cast ({BotBody.Mana}/{BotBody.PowerCost(resurrection)})" :
                        BotBody.IsBeingInterruptedByOther ? BotGroupSupport.BlockInterrupted : "resurrection on recast");
                    return false;
                }
                GameLiving corpse = BotGroupSupport.ReserveResurrection(BotBody, resurrection);
                if (corpse != null)
                {
                    GameObject previous = BotBody.TargetObject;
                    BotBody.attackComponent.StopAttack();
                    BotBody.StopFollowing();
                    BotBody.StopMoving();
                    BotBody.TargetObject = corpse;
                    if (BotBody.CastSpell(resurrection, m_mobSpellLine, false)) return true;
                    BotBody.TargetObject = previous;
                    BotGroupSupport.CancelResurrection(BotBody);
                    ReportResurrectionBlock(resurrection, BotBody.castingComponent.HasPendingSkillRequests
                        ? "another cast was already queued" : BotGroupSupport.BlockCastRefused, corpse);
                    return false;
                }
                ReportResurrectionBlock(resurrection, null);
            }
            Group resurrectGroup = Body.Group; // read once: the group can disband between two reads
            if (resurrection == null || resurrectGroup == null || Body.InCombat || resurrectGroup.GetMembersInTheGroup().Any(m => m.IsAlive && m.InCombat) || Body.IsCasting || !CheckHealSpell(resurrection))
                return false;

            int range = BotBody.castingComponent.CalculateSpellRange(resurrection);
            bool regrouping = AutonomousBotGroupCoordinator.IsRecovering(BotBody);
            GameLiving deadMember = resurrectGroup.GetMembersInTheGroup()
                .Where(member => member != Body && !member.IsAlive && member.ObjectState is GameObject.eObjectState.Active &&
                                 member.CurrentRegionID == Body.CurrentRegionID)
                // Raise nearby casualties, but do not abandon recovery to chase
                // a distant corpse back into the failed pull/dungeon room.
                .Where(member => !regrouping || BotBody.IsWithinRadius(member, range))
                .OrderBy(member => member is GamePlayer ? 0 : 1)
                .ThenBy(Body.GetDistanceTo)
                .FirstOrDefault();
            if (deadMember == null)
                return false;

            if (!BotBody.IsWithinRadius(deadMember, range) || !BotGroupSupport.HasCorpseLineOfSight(BotBody, deadMember))
            {
                Vector3 current = new(BotBody.X, BotBody.Y, BotBody.Z);
                Vector3 desired = new(deadMember.X, deadMember.Y, deadMember.Z);
                AutonomousThreatAwarePathing.SafeStep step = AutonomousThreatAwarePathing.ChooseStep(BotBody, current, desired, 900);
                BotBody.PathTo(step.Position, BotBody.MaxSpeed);
                return true;
            }

            // In-range corpses must obtain the shared reservation above.
            return false;
        }

        #endregion
    }
}
