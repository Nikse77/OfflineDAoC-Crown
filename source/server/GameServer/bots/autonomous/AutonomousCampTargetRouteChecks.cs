using System;
using System.Collections.Generic;
using System.Numerics;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-21: the reachability proofs of one camp target search. A solo Blademaster at a source-empty rock sheerie
    /// camp made 702 corridor checks (3.6 s, twice in 30 s) because every unreachable candidate was proved again in each of
    /// the search's three passes. Within one search a candidate is proved at most once, and at most
    /// <see cref="MaxChecksPerSearch"/> candidates are proved, and none starts after <see cref="MaxSearchMilliseconds"/>
    /// (owner 2026-12-22); the rest wait for the next turn (the failures are remembered by the caller, so the next turn
    /// proves the next candidates). Pure.
    /// </summary>
    public sealed class AutonomousCampTargetRouteChecks
    {
        public const int MaxChecksPerSearch = 12;

        /// <summary>
        /// Owner 2026-12-22: no new proof starts once a search has spent this long. An unreachable candidate costs about 40
        /// corridor checks (the direct route, then every melee approach around it): twelve of them took 2.2 s, three turns in
        /// a row (Wilisred at a stonecrush rockgrinder camp, 480 corridor checks each). The proof under way always finishes.
        /// </summary>
        public const int MaxSearchMilliseconds = 100;

        /// <summary>
        /// Owner 2026-12-22: a search that proved at least this many candidates and reached none asks whether the bot
        /// stands on a cut-off scrap of navmesh (Wilisred, Dartmoor: from his spot none of 30 rockgrinders was
        /// reachable, from 50 units east all of them were).
        /// </summary>
        public const int FloorStepAfterFailures = 2;

        /// <summary>The scrap check runs at most this often per bot.</summary>
        public const int FloorStepRetryMilliseconds = 10_000;

        /// <summary>
        /// True when the search should check for a cut-off scrap under the bot (and step off it). Outdoors only: in a
        /// dungeon targets behind a wall or on another floor fail all the time, and the floor search (512-unit exit probes,
        /// 256 units of height) could put the bot through a wall or onto another floor.
        /// </summary>
        public static bool ShouldTryFloorStep(int checks, int reached, bool busy, bool dungeon, long now, long nextAllowedTick) =>
            !busy && !dungeon && checks >= FloorStepAfterFailures && reached == 0 && now >= nextAllowedTick;

        private readonly Func<long> _clock;
        private long _startedAt = -1;

        public AutonomousCampTargetRouteChecks(Func<long> clock = null)
        {
            _clock = clock ?? (() => Environment.TickCount64);
        }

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

        /// <summary>The proofs of this search that found a route.</summary>
        public int Reached { get; private set; }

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
            long now = _clock();
            if (_startedAt < 0)
                _startedAt = now;
            else if (now - _startedAt >= MaxSearchMilliseconds)
                return false;
            Checks++;
            bool reachable = prove();
            if (reachable)
                Reached++;
            _results[objectId] = reachable;
            return reachable;
        }
    }
}
