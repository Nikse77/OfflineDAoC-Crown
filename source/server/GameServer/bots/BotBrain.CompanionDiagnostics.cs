using DOL.GS;

namespace DOL.AI.Brain
{
    public partial class BotBrain
    {
        private string _companionStateKey;
        private long _nextFollowCheckTick;

        /// <summary>
        /// Owner 2026-11-20: companions did not follow after a fight, as if they were still in combat when they were not. A line is
        /// logged whenever one of these values changes for a companion of a player's group: the state, the aggro, the combat flag, the
        /// ordered pull target, the rest. It only reads; it changes nothing.
        /// </summary>
        /// <summary>
        /// Owner 2026-11-20: a companion more than 650 units from its leader does not run the buff pass (it returned from the turn before the
        /// Follow state, so a healer that finished a fight away from the formation stood casting buffs and never walked back). It walks back
        /// first and buffs from the formation.
        /// </summary>
        private bool TooFarFromLeaderToBuff()
        {
            GamePlayer leader = AssistedPlayer;
            return BotBody?.IsTemporaryGroupHelper == true && BotBody.IsPlayerLedGroup && leader is { IsAlive: true } &&
                   leader.CurrentRegion == Body.CurrentRegion && !Body.IsWithinRadius(leader, 650);
        }

        private string _lastBuffLogKey = string.Empty;
        private long _nextBuffLogTick;

        /// <summary>
        /// Owner 2026-11-20: one line for the buff of a companion of a player's group (spell, target, distances, whether the cast was issued; a null
        /// spell is a walk toward a member out of range), when it changes or every 10 seconds: to see which buff a stuck healer repeats.
        /// </summary>
        private void LogCompanionBuff(Spell spell, GameLiving target, bool cast)
        {
            if (BotBody?.IsPlayerLedGroup != true || !log.IsInfoEnabled)
                return;
            string key = $"{spell?.ID}|{target?.Name}|{cast}";
            if (key == _lastBuffLogKey && GameLoop.GameLoopTime < _nextBuffLogTick)
                return;
            _lastBuffLogKey = key;
            _nextBuffLogTick = GameLoop.GameLoopTime + 10_000;
            GamePlayer leader = AssistedPlayer;
            log.Info($"COMPANION_BUFF bot={Body.Name} spell=\"{spell?.Name ?? "(walk to a member out of range)"}\" spellTarget={spell?.Target} range={spell?.Range} " +
                     $"target=\"{target?.Name}\" targetDistance={(target == null ? -1 : (int)Body.GetDistanceTo(target))} " +
                     $"leaderDistance={(leader == null ? -1 : (int)Body.GetDistanceTo(leader))} cast={cast}");
        }

        /// <summary>The name of the spell being cast now, or empty.</summary>
        private string CastingSpellName() => Body.castingComponent?.SpellHandler?.Spell?.Name ?? string.Empty;

        private void LogCompanionState()
        {
            if (BotBody?.IsPlayerLedGroup != true || !log.IsInfoEnabled)
                return;

            GamePlayer leader = AssistedPlayer;
            eFSMStateType? state = FSM.GetCurrentState()?.StateType;
            GameLiving ordered = _orderedPullTarget;

            // Owner 2026-11-20: the healers of a player's group did not come back to the formation after a fight. While a support companion is in
            // the Follow state and more than 400 units from its leader, every 5 seconds: where it is, whether it moves, whether the hold of the
            // healers (CompanionHealerCombatHold) applies and who counts as fighting for it.
            if (state == eFSMStateType.FOLLOW && leader != null && !HasAggro && leader.CurrentRegion == Body.CurrentRegion &&
                GameLoop.GameLoopTime >= _nextFollowCheckTick && BotPartyRoles.IsSupport(BotBody) && Body.GetDistanceTo(leader) > 400)
            {
                _nextFollowCheckTick = GameLoop.GameLoopTime + 5_000;
                log.Info($"COMPANION_FOLLOW_CHECK bot={Body.Name} distance={(int)Body.GetDistanceTo(leader)} moving={Body.IsMoving} " +
                         $"casting={Body.IsCasting} spell=\"{CastingSpellName()}\" holds={CompanionHealerCombatHold.Holds(BotBody, leader)} " +
                         $"fighting=\"{CompanionHealerCombatHold.FightingNames(BotBody, leader)}\" walkingToStation={_walkingToStation} " +
                         $"formationOrder={CompanionFollowPolicy.HasFormationOrder(BotBody)} leaderMoving={leader.IsMoving}");
            }

            string key = $"{state}|{HasAggro}|{Body.InCombat}|{ordered?.Name}|{BotBody.IsRecoveryResting}|{Body.IsCasting}";
            if (key == _companionStateKey)
                return;

            _companionStateKey = key;
            log.Info($"COMPANION_STATE bot={Body.Name} state={state} hasAggro={HasAggro} aggroTargets={AggroList.Count} " +
                     $"inCombat={Body.InCombat} ordered=\"{ordered?.Name}\" resting={BotBody.IsRecoveryResting} casting={Body.IsCasting} " +
                     $"spell=\"{CastingSpellName()}\" " +
                     $"target=\"{Body.TargetObject?.Name}\" leaderDistance={(leader == null ? -1 : (int)Body.GetDistanceTo(leader))} " +
                     $"leaderInCombat={leader?.InCombat} leaderAttacking={leader?.IsAttacking}");
        }
    }
}
