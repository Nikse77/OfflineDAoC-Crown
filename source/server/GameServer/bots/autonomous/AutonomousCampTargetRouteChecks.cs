using System;
using System.Collections.Generic;
using System.Numerics;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-21: the reachability proofs of one camp target search. A solo Blademaster at a source-empty rock sheerie
    /// camp made 702 corridor checks (3.6 s, twice in 30 s) because every unreachable candidate was proved again in each of
    /// the search's three passes. Within one search a candidate is proved at most once, and at most
    /// <see cref="MaxChecksPerSearch"/> candidates are proved; the rest wait for the next turn (the failures are remembered
    /// by the caller, so the next turn proves the next candidates). Pure.
    /// </summary>
    public sealed class AutonomousCampTargetRouteChecks
    {
        public const int MaxChecksPerSearch = 12;

        /// <summary>A failed proof is trusted this long while bot and target stay put (moved from the Savage policy 2026-12-21).</summary>
        public const int FailedRouteRetryMilliseconds = 6_000;

        // A normal short patrol step must not force the same failed native path
        // probe on the next brain tick. A materially new approach still retries.
        private const int FailedRouteOriginMovement = 512;
        private const int FailedRouteTargetMovement = 64;

        public readonly record struct FailedTargetRoute(long FailedAtTick, ushort RegionId,
            int OriginZoneId, int TargetZoneId, Vector3 Origin, Vector3 Target);

        // Only cache a failed native corridor. A reachable target is always
        // rechecked before a new pull, and movement or a zone change retries a
        // failed path immediately instead of trusting an old negative answer.
        public static bool ShouldDelayRetry(FailedTargetRoute failure,
            long nowTick, ushort regionId, int originZoneId, int targetZoneId,
            Vector3 origin, Vector3 target) =>
            nowTick >= failure.FailedAtTick &&
            nowTick - failure.FailedAtTick < FailedRouteRetryMilliseconds &&
            failure.RegionId == regionId &&
            failure.OriginZoneId == originZoneId &&
            failure.TargetZoneId == targetZoneId &&
            Vector3.DistanceSquared(failure.Origin, origin) <=
                FailedRouteOriginMovement * FailedRouteOriginMovement &&
            Vector3.DistanceSquared(failure.Target, target) <=
                FailedRouteTargetMovement * FailedRouteTargetMovement;

        private readonly Dictionary<ushort, bool> _results = new();

        /// <summary>The proofs run so far in this search.</summary>
        public int Checks { get; private set; }

        /// <summary>
        /// The result for <paramref name="objectId"/>: the earlier proof of this search, else a new one while the budget
        /// lasts, else false (not proved this turn).
        /// </summary>
        public bool IsReachable(ushort objectId, Func<bool> prove)
        {
            if (_results.TryGetValue(objectId, out bool known))
                return known;
            if (Checks >= MaxChecksPerSearch)
                return false;
            Checks++;
            bool reachable = prove();
            _results[objectId] = reachable;
            return reachable;
        }
    }
}
