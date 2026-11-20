using DOL.GS;

namespace DOL.AI.Brain
{
    public partial class BotBrain
    {
        private string _companionStateKey;

        /// <summary>
        /// Owner 2026-11-20: companions did not follow after a fight, as if they were still in combat when they were not. A line is
        /// logged whenever one of these values changes for a companion of a player's group: the state, the aggro, the combat flag, the
        /// ordered pull target, the rest. It only reads; it changes nothing.
        /// </summary>
        private void LogCompanionState()
        {
            if (BotBody?.IsPlayerLedGroup != true || !log.IsInfoEnabled)
                return;

            GamePlayer leader = AssistedPlayer;
            eFSMStateType? state = FSM.GetCurrentState()?.StateType;
            GameLiving ordered = _orderedPullTarget;
            string key = $"{state}|{HasAggro}|{Body.InCombat}|{ordered?.Name}|{BotBody.IsRecoveryResting}|{Body.IsCasting}";
            if (key == _companionStateKey)
                return;

            _companionStateKey = key;
            log.Info($"COMPANION_STATE bot={Body.Name} state={state} hasAggro={HasAggro} aggroTargets={AggroList.Count} " +
                     $"inCombat={Body.InCombat} ordered=\"{ordered?.Name}\" resting={BotBody.IsRecoveryResting} casting={Body.IsCasting} " +
                     $"target=\"{Body.TargetObject?.Name}\" leaderDistance={(leader == null ? -1 : (int)Body.GetDistanceTo(leader))} " +
                     $"leaderInCombat={leader?.InCombat} leaderAttacking={leader?.IsAttacking}");
        }
    }
}
