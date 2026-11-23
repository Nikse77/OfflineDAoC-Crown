using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-02, on how an RvR party reunites in the frontier: the rendezvous of the members is always the
    /// leader; a released member waits where it reappears until the leader is inside the pickup radius and then walks
    /// back into formation; the leader chooses where to go only after all its members are in formation, except those that
    /// released, and goes to fetch a released comrade with the rest of the party following. The distances that decide it
    /// live here so both sides read the same number.
    /// </summary>
    public static class AutonomousRvrPickup
    {
        /// <summary>
        /// Owner 2026-11-02: the waiting member returns to formation when the leader is within 2,000 units. At that
        /// distance it leaves the keep and walks back into formation, and a party gathered at a released leader may start
        /// moving again.
        /// </summary>
        public const int PickupRadius = 2_000;

        /// <summary>
        /// Owner 2026-11-02: the leader goes all the way to the waiting comrade: it does not stop at the meeting distance,
        /// it walks on to the comrade and only gives up the fetch this close.
        /// </summary>
        public const int FetchRadius = 600;

        /// <summary>
        /// Owner 2026-11-02: the combat leash in both directions, a different rule from the meeting distance above.
        /// </summary>
        public const int LeashRadius = 2_000;

        /// <summary>The released member walks the last stretch once its leader is this close.</summary>
        public static bool MemberJoinsLeader(double distanceToLeader) => distanceToLeader <= PickupRadius;

        /// <summary>The leader keeps marching to the comrade until it is this close, so it really goes to it.</summary>
        public static bool LeaderKeepsFetching(double distanceToKeep) => distanceToKeep > FetchRadius;

        /// <summary>Owner 2026-11-02: 2,000 units is the leash for a fighter too. Beyond it the member drops the chase
        /// and comes back into formation.</summary>
        public static bool MemberReturnsToFormation(double distanceToLeader) => distanceToLeader > LeashRadius;

        /// <summary>The leader has the same leash. Chasing a target must never cost it the party: past the radius from its
        /// nearest member it drops the chase and walks back to them.</summary>
        public static bool LeaderMustReturn(double distanceToNearestMember) => distanceToNearestMember > LeashRadius;

        /// <summary>
        /// Owner 2026-11-02: a leader that released at the frontier keep is the last of its group to fall, so it is the
        /// natural rally point: it leaves only once every living comrade is around it (inside the pickup radius), or once
        /// the bounded wait has run out so one unreachable comrade cannot pin the whole warband to that gate.
        /// </summary>
        public const long KeepGatherMilliseconds = 180_000;

        public static bool PartyMayLeaveKeep(double distanceToFarthestLivingComrade, long waitedMilliseconds) =>
            distanceToFarthestLivingComrade <= PickupRadius || waitedMilliseconds >= KeepGatherMilliseconds;

        /// <summary>
        /// Owner 2026-11-23: a party does not change frontier while a released comrade waits at a keep. Crossing to the
        /// region of a waiting comrade is allowed (that is how the leader goes to fetch it); a crossing to any other
        /// region is refused until the released members have been recovered.
        /// </summary>
        public static bool FrontierChangeBlocked(IEnumerable<ushort> waitingRegions, ushort destinationRegion) =>
            waitingRegions.Any() && !waitingRegions.Contains(destinationRegion);
    }
}
