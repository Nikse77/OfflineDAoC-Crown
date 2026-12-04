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
        /// path-specific move of the leader (keep, relic, battleground, stable, ...). The objective and goal override the
        /// coordinator directive for parties that are not coordinator sessions (the battleground squads).
        /// </summary>
        public sealed record Context(string Place, string TargetId, bool AtFinalPost, Func<bool> MoveLeader,
            eAutonomousObjectiveKind? Objective = null, string Goal = null);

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

        /// <summary>The keep approach: an assault or defense keep. Patrol, roam and relic destinations keep their own point.</summary>
        public static bool IsKeepDestination(string id) =>
            id?.StartsWith("rvr-keep-", StringComparison.Ordinal) == true;

        /// <summary>The keep patrol anchor: the roam road around a frontier keep.</summary>
        public static bool IsKeepPatrolDestination(string id) =>
            id?.StartsWith("rvr-roam-", StringComparison.Ordinal) == true;

        /// <summary>
        /// Owner 2026-11-26: a PvE party entering a dungeon staging area, or one whose crossing has already begun, may
        /// walk on instead of holding at the zone line.
        /// </summary>
        public static bool PveCrossingAllowsTravel(bool enteringStagingArea, bool crossingStarted) =>
            enteringStagingArea || crossingStarted;

        /// <summary>
        /// Owner 2026-11-26: the 600/300 hold is skipped for the two PvE crossing exceptions. The decision lives here
        /// so the leader evaluates the exception before it stops, not after.
        /// </summary>
        public static bool HoldsAtPveCrossing(bool wouldHold, bool enteringStagingArea, bool crossingStarted) =>
            wouldHold && !PveCrossingAllowsTravel(enteringStagingArea, crossingStarted);

        /// <summary>
        /// Owner 2026-12-05: at an enemy assault keep the ordinary 600/300 march hold must not
        /// stop and restart the group while the rams work: Caer Benowyc logged waiting farthest=732,
        /// going on farthest=101, waiting farthest=887, going on farthest=94 in one minute. Once
        /// the group is close to the objective the keep-approach post owns the halt; stragglers catch
        /// up to the leader there. PvE, battlegrounds and own-keep defenses keep the march hold.
        /// </summary>
        public static bool SkipsMarchHoldAtAssaultKeep(bool rvr, bool enemyKeep, bool sameRegion,
            bool withinObjectiveRadius) =>
            rvr && enemyKeep && sameRegion && withinObjectiveRadius;
    }
}
