using System;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-25: one patrol method for every autonomous group travel. The members always follow their leader in formation
    /// (FollowDynamicGroupLeader); the leader walks its own route and holds the group together with the 600/300 rule. The initial
    /// rendezvous and the final keep posts are the only exceptions: the group is not formed yet, or the travel is over; there the
    /// leader is left to the caller. Pure decisions live here so the paths can share them and the tests can pin them without a
    /// live GameBot.
    /// </summary>
    public static class AutonomousGroupTravelPolicy
    {
        public enum Decision
        {
            /// <summary>Not a dynamic group, the final post, or a leader that is dead or still assembling: the caller keeps its own path.</summary>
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
            if (!dynamicGroup || atFinalPost)
                return Decision.NotHandled;
            // A member always goes through the helper, also during the initial assembly or when its leader has just fallen:
            // FollowDynamicGroupLeader already does the right thing (it lets the coordinator replace the leader).
            if (!isLeader)
                return Decision.FollowLeader;
            // The leader only walks its road when it is alive and the group is formed.
            if (!leaderAlive || assembling)
                return Decision.NotHandled;
            return Decision.LeaderMove;
        }

        /// <summary>
        /// Owner 2026-11-25: the attack march's own hold. The party's living leader is authoritative even when the directive
        /// still names a dead or replaced leader; a plain member is never turned into the leader here.
        /// </summary>
        public static Decision DecideLeaderOnly(bool dynamicGroup, bool groupLeader, bool leaderAlive, bool assembling,
            bool atFinalPost)
        {
            if (!dynamicGroup || !groupLeader || !leaderAlive || assembling || atFinalPost)
                return Decision.NotHandled;
            return Decision.LeaderMove;
        }

        /// <summary>The keep approach: an assault or defense keep. Patrol, roam and relic destinations keep their own point.</summary>
        public static bool IsKeepDestination(string id) =>
            id?.StartsWith("rvr-keep-", StringComparison.Ordinal) == true;

        /// <summary>The keep patrol anchor: the roam road around a frontier keep.</summary>
        public static bool IsKeepPatrolDestination(string id) =>
            id?.StartsWith("rvr-roam-", StringComparison.Ordinal) == true;
    }
}
