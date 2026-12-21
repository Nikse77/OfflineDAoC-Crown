using System;
using System.Collections.Generic;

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
