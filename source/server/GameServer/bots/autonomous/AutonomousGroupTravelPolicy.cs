using System;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-25: one patrol method for every autonomous group travel. The members follow their leader in formation
    /// (FollowDynamicGroupLeader); the leader walks its own route and holds the group together with the 600/300 rule. The
    /// initial rendezvous and the final keep posts are the only exceptions: the group is not formed yet, or the travel is over.
    /// Pure decisions live here so the paths can share them and the tests can pin them without a live GameBot.
    /// </summary>
    public static class AutonomousGroupTravelPolicy
    {
        public enum Decision
        {
            /// <summary>Not a dynamic group, a dead leader, the initial assembly or the final post: the caller keeps its own path.</summary>
            NotHandled,
            /// <summary>A group member follows the leader in formation.</summary>
            FollowLeader,
            /// <summary>The leader holds for its members and then walks its own route.</summary>
            LeaderMove,
        }

        /// <summary>
        /// One group travel: the place shown while waiting, the target for the logs, the final-post exception and the
        /// path-specific move of the leader (keep, relic, battleground, stable, ...).
        /// </summary>
        public sealed record Context(string Place, string TargetId, bool AtFinalPost, Func<bool> MoveLeader);

        public static Decision Decide(bool dynamicGroup, bool leaderAlive, bool isLeader, bool assembling, bool atFinalPost)
        {
            if (!dynamicGroup || !leaderAlive || assembling || atFinalPost)
                return Decision.NotHandled;
            return isLeader ? Decision.LeaderMove : Decision.FollowLeader;
        }

        /// <summary>The keep approach: an assault or defense keep. Patrol, roam and relic destinations keep their own point.</summary>
        public static bool IsKeepDestination(string id) =>
            id?.StartsWith("rvr-keep-", StringComparison.Ordinal) == true;
    }
}
