using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-06: the realm crowns are presentation-only titles. Players and gamebots share one
    /// ranking: level, then realm points, then name. The realm separates the two offices. The reigning
    /// High King is present while his own client is Playing, WorldEnter or Linkdead; candidates come
    /// from clients in Playing or Linkdead, and from bots still registered in AutonomousBotRegistry.
    /// The in-world object state is never part of these rules.
    /// </summary>
    public static class RealmCrownPolicy
    {
        public readonly record struct Candidate(eRealm Realm, string Name, int Level, long RealmPoints);

        /// <summary>Lower is better: highest level, then most realm points, then ordinal name.</summary>
        public static int Compare(Candidate left, Candidate right)
        {
            int byLevel = right.Level.CompareTo(left.Level);
            if (byLevel != 0)
                return byLevel;
            int byPoints = right.RealmPoints.CompareTo(left.RealmPoints);
            if (byPoints != 0)
                return byPoints;
            return string.Compare(left.Name, right.Name, StringComparison.Ordinal);
        }

        public static Candidate? Best(IEnumerable<Candidate> candidates)
        {
            if (candidates == null)
                return null;

            Candidate? best = null;
            foreach (Candidate candidate in candidates)
                if (!best.HasValue || Compare(candidate, best.Value) < 0)
                    best = candidate;
            return best;
        }

        public static Candidate? BestForRealm(IEnumerable<Candidate> candidates, eRealm realm) =>
            Best(candidates?.Where(candidate => candidate.Realm == realm));

        public static IReadOnlyList<Candidate> Rank(IEnumerable<Candidate> candidates) =>
            (candidates ?? []).OrderBy(candidate => candidate, Comparer<Candidate>.Create(Compare)).ToArray();

        /// <summary>True when both candidates name the same office, even if their level or points changed since the election.</summary>
        public static bool SameOffice(Candidate? left, Candidate? right) =>
            left.HasValue && right.HasValue && left.Value.Realm == right.Value.Realm &&
            string.Equals(left.Value.Name, right.Value.Name, StringComparison.Ordinal);

        /// <summary>
        /// The reigning High King is present while the client still owns this character and is in
        /// Playing, WorldEnter (the loading screen) or Linkdead.
        /// </summary>
        public static bool IsSessionPresent(GameClient.eClientState state, bool samePlayer)
        {
            if (!samePlayer)
                return false;

            return state is GameClient.eClientState.Playing or GameClient.eClientState.WorldEnter
                or GameClient.eClientState.Linkdead;
        }

        /// <summary>A vacant High King throne is taken by the first normal player who enters; an occupied one is not challenged.</summary>
        public static Candidate? HighKingOnLogin(Candidate? current, Candidate? entrant) => current ?? entrant;

        /// <summary>The online list contains every player whose session is still present, including one loading a region.</summary>
        public static Candidate? HighKingOnLogout(Candidate? current, Candidate? leaving, IEnumerable<Candidate> online)
        {
            if (!current.HasValue)
                return null;
            if (!SameOffice(current, leaving))
                return current;
            return BestForRealm(online, current.Value.Realm);
        }

        /// <summary>Before the login ramp the King is vacant; afterwards the current King stays, or the best registered bot takes it.</summary>
        public static Candidate? KingAfterRamp(Candidate? current, eRealm realm, IEnumerable<Candidate> active,
            bool rampFinished) =>
            rampFinished ? current ?? BestForRealm(active, realm) : null;

        /// <summary>The King is re-ranked when its objective, assignment or phase changes; the best registered bot wins.</summary>
        public static Candidate? KingAfterAssignment(eRealm realm, IEnumerable<Candidate> active) =>
            BestForRealm(active, realm);

        public static Candidate? KingAfterRemoval(Candidate? current, Candidate? leaving, eRealm realm,
            IEnumerable<Candidate> active)
        {
            if (!current.HasValue)
                return null;
            if (!SameOffice(current, leaving))
                return current;
            return BestForRealm(active, realm);
        }
    }
}
