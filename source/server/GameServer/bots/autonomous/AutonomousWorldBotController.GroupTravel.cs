namespace DOL.GS
{
    public sealed partial class AutonomousWorldBotController
    {
        /// <summary>
        /// Owner 2026-11-25: the only entry point of a group travel. A member follows the leader in formation; the leader holds
        /// for its members with the 600/300 rule and then walks the path-specific road passed as a delegate. The initial assembly
        /// and the final post are left to the caller, which is the only one that knows when the travel is over.
        /// </summary>
        private bool TryGroupTravel(GameBot bot, AutonomousGroupTravelPolicy.Context context)
        {
            if (bot == null || context == null)
                return false;
            GameBot leader = _groupDirective?.Leader;
            AutonomousGroupTravelPolicy.Decision decision = AutonomousGroupTravelPolicy.Decide(
                _groupDirective?.IsDynamic == true, leader?.IsAlive == true, leader == bot,
                AutonomousBotGroupCoordinator.IsAssembling(bot), context.AtFinalPost);
            switch (decision)
            {
                case AutonomousGroupTravelPolicy.Decision.FollowLeader:
                    return FollowDynamicGroupLeader(bot, _groupDirective);
                case AutonomousGroupTravelPolicy.Decision.LeaderMove:
                    if (HoldForOwnGroup(bot, context.Place, context.TargetId))
                        return true;
                    return context.MoveLeader != null && context.MoveLeader();
                default:
                    return false;
            }
        }
    }
}
