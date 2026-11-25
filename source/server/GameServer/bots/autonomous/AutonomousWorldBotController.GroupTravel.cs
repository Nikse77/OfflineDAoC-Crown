using System.Numerics;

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

        /// <summary>
        /// Owner 2026-11-25: the keep approach uses the single helper. A follower follows the leader until the leader is at the
        /// keep and the follower is back within 600, then the caller gives it its post; the leader holds with the same 600/300 rule
        /// and then walks its own keep road. The current arrival radius and final-post condition are kept.
        /// </summary>
        private bool TryKeepGroupTravel(GameBot bot, CampDestination destination, int arrivalRadius)
        {
            if (_groupDirective?.IsDynamic != true || destination == null ||
                !AutonomousGroupTravelPolicy.IsKeepDestination(destination.Id) ||
                GameRelic.IsPlayerCarryingRelic(bot) || AutonomousBotGroupCoordinator.IsAssembling(bot))
                return false;
            GameBot leader = _groupDirective.Leader;
            bool finalPost = leader != null && leader != bot && leader.IsAlive &&
                leader.CurrentRegionID == destination.RegionId &&
                Vector2.Distance(new(leader.X, leader.Y), new(destination.X, destination.Y)) <= arrivalRadius &&
                bot.GetDistanceTo(leader) <= AutonomousGroupPace.CompactTrailRadius;
            return TryGroupTravel(bot, new AutonomousGroupTravelPolicy.Context(
                destination.MonsterName, destination.Id, finalPost, null));
        }
    }
}
