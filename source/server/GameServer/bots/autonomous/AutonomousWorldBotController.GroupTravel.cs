using System.Numerics;
using DOL.GS.Keeps;

namespace DOL.GS
{
    public sealed partial class AutonomousWorldBotController
    {
        /// <summary>Owner 2026-11-27: a group member follows its own leader, never the army column. The leaderless
        /// and directive-gap cases wait with the party instead of taking an army slot.</summary>
        public enum OwnGroupLeaderDecision
        {
            /// <summary>Solo bot or group leader: the army/group-leader path applies.</summary>
            NotAGroupMember,
            /// <summary>Follow the living own group leader through the shared group travel helper.</summary>
            Follow,
            /// <summary>The own leader died; wait for the coordinator's elected successor.</summary>
            WaitForSuccessor,
            /// <summary>The group directive does not point at the own leader yet; hold with the party.</summary>
            WaitForDirective
        }

        /// <summary>Owner 2026-11-27: the march decision for a group member. It keeps a leaderless member and a
        /// member whose directive is not yet aligned out of the army formation column.</summary>
        public static OwnGroupLeaderDecision DecideOwnGroupLeader(bool hasGroup, bool botIsOwnLeader,
            bool hasLivingOwnLeader, bool directiveLeaderIsOwnLeader)
        {
            if (!hasGroup || botIsOwnLeader)
                return OwnGroupLeaderDecision.NotAGroupMember;
            if (!hasLivingOwnLeader)
                return OwnGroupLeaderDecision.WaitForSuccessor;
            return directiveLeaderIsOwnLeader ? OwnGroupLeaderDecision.Follow : OwnGroupLeaderDecision.WaitForDirective;
        }

        /// <summary>
        /// Owner 2026-11-25: the only entry point of a group travel. A member follows the leader in formation; the leader holds
        /// for its members with the 600/300 rule and then walks the path-specific road passed as a delegate. The initial
        /// rendezvous (PvE and RvR alike) and the final post are left to the caller, which is the only one that knows when the
        /// travel is over.
        /// </summary>
        private bool TryGroupTravel(GameBot bot, AutonomousGroupTravelPolicy.Context context)
        {
            if (bot == null || context == null)
                return false;
            GameBot leader = _groupDirective?.Leader;
            bool assembling = AutonomousBotGroupCoordinator.IsAssembling(bot) ||
                              AutonomousBotGroupCoordinator.IsInitialMeetup(bot);
            AutonomousGroupTravelPolicy.Decision decision = AutonomousGroupTravelPolicy.Decide(
                _groupDirective?.IsDynamic == true, leader?.IsAlive == true, leader == bot, assembling,
                context.AtFinalPost);
            switch (decision)
            {
                case AutonomousGroupTravelPolicy.Decision.FollowLeader:
                    return FollowDynamicGroupLeader(bot, _groupDirective);
                case AutonomousGroupTravelPolicy.Decision.LeaderMove:
                    if (HoldForOwnGroup(bot, context.Place, context.TargetId, context.Objective, context.Goal))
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
        /// through the same helper. Only the leader of the group may take this path; until the promotion is visible the
        /// carrier keeps its own way home.
        /// </summary>
        private bool TryRvrRelicGroupTravel(GameBot bot, CampDestination destination)
        {
            if (_groupDirective?.IsDynamic != true ||
                _groupDirective.ObjectiveKind != eAutonomousObjectiveKind.RvR ||
                _groupDirective.Leader != bot)
                return false;
            return TryGroupTravel(bot, new AutonomousGroupTravelPolicy.Context(
                destination?.MonsterName ?? "the relic", destination?.Id ?? "relic-home", false, null));
        }

        /// <summary>
        /// Owner 2026-11-25: the attack march's own-group travel. The march leader and the group leaders hold for their own
        /// group with the same 600/300 rule. Only a group leader may take this path; the march never turns a member into
        /// the leader here.
        /// </summary>
        private bool TryRvrMarchGroupTravel(GameBot bot, AbstractGameKeep keep, string targetId)
        {
            if (_groupDirective?.IsDynamic != true ||
                _groupDirective.ObjectiveKind != eAutonomousObjectiveKind.RvR ||
                _groupDirective.Leader != bot || keep == null)
                return false;
            return TryGroupTravel(bot, new AutonomousGroupTravelPolicy.Context(keep.Name, targetId, false, null));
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
