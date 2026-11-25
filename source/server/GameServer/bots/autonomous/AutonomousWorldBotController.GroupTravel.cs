using System.Numerics;

namespace DOL.GS
{
    public sealed partial class AutonomousWorldBotController
    {
        /// <summary>
        /// Owner 2026-11-25: the only entry point of a group travel. A member follows the leader in formation; the leader holds
        /// for its members with the 600/300 rule and then walks the path-specific road passed as a delegate. The initial
        /// rendezvous (PvE and RvR alike) and the final post are left to the caller, which is the only one that knows when the
        /// travel is over.
        /// </summary>
        private bool TryGroupTravel(GameBot bot, AutonomousGroupTravelPolicy.Context context, bool leaderOnly = false)
        {
            if (bot == null || context == null)
                return false;
            GameBot leader = _groupDirective?.Leader;
            bool assembling = AutonomousBotGroupCoordinator.IsAssembling(bot) ||
                              AutonomousBotGroupCoordinator.IsInitialMeetup(bot);
            AutonomousGroupTravelPolicy.Decision decision = leaderOnly
                ? AutonomousGroupTravelPolicy.DecideLeaderOnly(_groupDirective?.IsDynamic == true,
                    bot.Group?.LivingLeader == bot, bot.IsAlive, assembling, context.AtFinalPost)
                : AutonomousGroupTravelPolicy.Decide(_groupDirective?.IsDynamic == true, leader?.IsAlive == true,
                    leader == bot, assembling, context.AtFinalPost);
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
        /// Owner 2026-11-25: the RvR keep approach uses the single helper. A follower follows the leader until the leader is at
        /// the keep and the follower is back within 600, then the caller gives it its post; the leader holds with the same
        /// 600/300 rule and then walks its own keep road. The current arrival radius and final-post condition are kept.
        /// </summary>
        private bool TryRvrKeepGroupTravel(GameBot bot, CampDestination destination, int arrivalRadius)
        {
            if (_groupDirective?.IsDynamic != true || destination == null ||
                !AutonomousGroupTravelPolicy.IsKeepDestination(destination.Id) ||
                GameRelic.IsPlayerCarryingRelic(bot) ||
                AutonomousBotGroupCoordinator.IsAssembling(bot) || AutonomousBotGroupCoordinator.IsInitialMeetup(bot))
                return false;
            GameBot leader = _groupDirective.Leader;
            bool finalPost = leader != null && leader != bot && leader.IsAlive &&
                leader.CurrentRegionID == destination.RegionId &&
                Vector2.Distance(new(leader.X, leader.Y), new(destination.X, destination.Y)) <= arrivalRadius &&
                bot.GetDistanceTo(leader) <= AutonomousGroupPace.CompactTrailRadius;
            return TryGroupTravel(bot, new AutonomousGroupTravelPolicy.Context(
                destination.MonsterName, destination.Id, finalPost, null));
        }

        /// <summary>
        /// Owner 2026-11-25: the RvR patrol and roam road. A member follows the leader; the leader holds with 600/300 and then
        /// keeps its own road. The relic carrier keeps its own handling until its point.
        /// </summary>
        private bool TryRvrGroupTravel(GameBot bot, CampDestination destination)
        {
            if (_groupDirective?.IsDynamic != true ||
                _groupDirective.ObjectiveKind != eAutonomousObjectiveKind.RvR ||
                GameRelic.IsPlayerCarryingRelic(bot))
                return false;
            return TryGroupTravel(bot, new AutonomousGroupTravelPolicy.Context(
                destination?.MonsterName ?? _groupDirective.SharedGoal,
                destination?.Id ?? "rvr-patrol", false, null));
        }

        /// <summary>
        /// Owner 2026-11-25: the relic carrier leads its own return. The group follows it, and the carrier holds 600/300
        /// through the same helper; the carrier is allowed where the normal RvR wrapper excludes it. The carrier travels
        /// alone until the coordinator has promoted it.
        /// </summary>
        private bool TryRvrRelicGroupTravel(GameBot bot, CampDestination destination)
        {
            if (_groupDirective?.IsDynamic != true ||
                _groupDirective.ObjectiveKind != eAutonomousObjectiveKind.RvR)
                return false;
            return TryGroupTravel(bot, new AutonomousGroupTravelPolicy.Context(
                destination?.MonsterName ?? "the relic", destination?.Id ?? "relic-home", false, null),
                leaderOnly: true);
        }

        /// <summary>
        /// Owner 2026-11-25: the attack march's own-group travel. The march leader and the group leaders hold for their own
        /// group with the same 600/300 rule; a group member follows its own leader. The army column rules and the final posts
        /// stay outside, as today.
        /// </summary>
        private bool TryRvrMarchGroupTravel(GameBot bot, AbstractGameKeep keep, string targetId, bool leaderOnly)
        {
            if (_groupDirective?.IsDynamic != true ||
                _groupDirective.ObjectiveKind != eAutonomousObjectiveKind.RvR || keep == null)
                return false;
            return TryGroupTravel(bot, new AutonomousGroupTravelPolicy.Context(keep.Name, targetId, false, null), leaderOnly);
        }

        /// <summary>
        /// Owner 2026-11-25: the PvE camp and dungeon road. It uses the same patrol method as the RvR one, with its own name,
        /// status and log so a PvE hold can never be mistaken for an RvR one.
        /// </summary>
        private bool TryPveGroupTravel(GameBot bot, CampDestination destination)
        {
            if (_groupDirective?.IsDynamic != true ||
                _groupDirective.ObjectiveKind != eAutonomousObjectiveKind.GroupPve)
                return false;
            return TryGroupTravel(bot, new AutonomousGroupTravelPolicy.Context(
                destination?.MonsterName ?? _camp?.MonsterName ?? _groupDirective.SharedGoal,
                destination?.Id ?? _camp?.Id ?? "pve-camp", false, null));
        }
    }
}
