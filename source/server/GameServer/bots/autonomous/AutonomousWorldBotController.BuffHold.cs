namespace DOL.GS
{
    public sealed partial class AutonomousWorldBotController
    {
        // Owner 2026-11-17: since when the bot has not been walking (a fight counts: it stands), 0 while it walks.
        private long _standingSinceTick;
        private bool _holdingForBuffs;

        private void TrackStanding(GameBot bot)
        {
            if (bot.IsMoving) _standingSinceTick = 0;
            else if (_standingSinceTick == 0) _standingSinceTick = GameLoop.GameLoopTime;
        }

        private void EndBuffHold(GameBot bot)
        {
            if (!_holdingForBuffs) return;
            _holdingForBuffs = false;
            AutonomousBotGroupCoordinator.EndTravelBuffHold(bot);
        }

        /// <summary>
        /// Owner 2026-11-17: the leader of an RvR party on patrol or on the march that has stopped, for whatever reason, waits for its
        /// party's buffs before it goes on (AutonomousBotGroupCoordinator.HoldForBuffsAtStop). True while it stays where it is. The leader's
        /// own casts do not end the wait (it buffs with the others).
        /// </summary>
        private bool HoldForBuffsAtStop(GameBot bot, string where)
        {
            if (_standingSinceTick == 0 || bot.Group?.LivingLeader != bot || bot.InCombat || bot.IsAttacking ||
                !AutonomousBotGroupCoordinator.HoldForBuffsAtStop(bot, GameLoop.GameLoopTime - _standingSinceTick, where))
            {
                EndBuffHold(bot);
                return false;
            }
            _holdingForBuffs = true;
            bot.StopMovingOnPath();
            bot.StopMoving();
            SetStatus(bot, "Waiting for the party's buffs", _groupDirective?.SharedGoal,
                "The party stopped; the leader goes on when nobody has a buff left to cast");
            return true;
        }
    }
}
