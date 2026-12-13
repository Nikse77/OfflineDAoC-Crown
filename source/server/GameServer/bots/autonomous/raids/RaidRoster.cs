using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-07 (relic raid plan, recruitment choice b): a raid takes whole existing bot groups of its realm, at least
    /// four level-50 bots and no player, whatever they are doing: the King's group first, then the groups closest to the
    /// muster. Groups are never split, so the total reaches the wanted size or a little over. A reserved group keeps its
    /// members and leader; the ordinary task deadlines leave it alone until the raid releases it.
    /// </summary>
    public static class RaidRoster
    {
        /// <summary>A group the raid could take: its bot count, its distance to the muster and whether it is the King's.</summary>
        /// <summary>Busy (owner 2026-12-08): a member fights, or the group is in a siege or a defense; busy groups come after the free ones.</summary>
        /// <summary>Tier (owner 2026-12-09): where the group stands, see <see cref="RecruitPlace"/>; a lower tier comes first.</summary>
        public sealed record Candidate(object Key, int Size, double Distance, bool King, bool Busy = false, int Tier = 0);

        /// <summary>The leader stands in the muster's region: distance to the muster.</summary>
        public const int TierMusterRegion = 0;
        /// <summary>The leader stands in its realm's home frontier: distance to its realm's porter there.</summary>
        public const int TierHomeFrontier = 1;
        /// <summary>The leader stands in an enemy frontier: distance to its realm's porter there.</summary>
        public const int TierEnemyFrontier = 2;
        /// <summary>Anywhere else, or no porter of its realm in that region.</summary>
        public const int TierElsewhere = 3;

        /// <summary>
        /// Owner 2026-12-09: "bisogna migliorare il 'in un'altra regione' perche vengano presi gruppi vicini al keep portale".
        /// A leader outside the muster's region was "infinitely far" and every such group tied (a group in Odin's Gate was
        /// taken before one at the Albion porter). Its distance is now to its realm's porter in its own region, and its home
        /// frontier comes before an enemy one. Pure.
        /// </summary>
        public static (int Tier, double Distance) RecruitPlace(ushort leaderRegion, Vector2 leader, ushort musterRegion,
            Vector2 muster, ushort homeFrontier, bool inFrontier, Vector2? porter)
        {
            if (leaderRegion == musterRegion)
                return (TierMusterRegion, Vector2.Distance(leader, muster));
            if (!inFrontier || porter is not Vector2 at)
                return (TierElsewhere, double.MaxValue);
            return (leaderRegion == homeFrontier ? TierHomeFrontier : TierEnemyFrontier, Vector2.Distance(leader, at));
        }

        private static readonly object Sync = new();
        private static readonly Dictionary<Group, string> Reserved = new();

        /// <summary>
        /// The groups to take, King's group first and then the closest, until their bots reach <paramref name="target"/>;
        /// null when all the candidates together cannot reach it. <paramref name="available"/> is the bots of every
        /// candidate, for the "only N of 80" answer. Pure.
        /// </summary>
        public static Candidate[] PickGroups(IEnumerable<Candidate> candidates, int target, out int available) =>
            PickGroupsWithReserve(candidates, target, out available, out _);

        /// <summary>
        /// The picked groups and, in the same preference order, the candidates left out. A raid that cannot form one
        /// of its picked groups takes the next reserve instead of aborting the whole call. Pure.
        /// </summary>
        public static Candidate[] PickGroupsWithReserve(IEnumerable<Candidate> candidates, int target, out int available,
            out Candidate[] reserve)
        {
            Candidate[] ordered = (candidates ?? []).Where(c => c != null && c.Size > 0)
                .OrderByDescending(c => c.King).ThenBy(c => c.Busy).ThenBy(c => c.Tier).ThenBy(c => c.Distance).ToArray();
            available = ordered.Sum(c => c.Size);
            reserve = [];
            if (target <= 0)
                return [];
            if (available < target)
                return null;
            var picked = new List<Candidate>();
            int total = 0;
            foreach (Candidate candidate in ordered)
            {
                if (total >= target)
                    break;
                picked.Add(candidate);
                total += candidate.Size;
            }
            reserve = ordered.Skip(picked.Count).ToArray();
            return picked.ToArray();
        }

        public static bool IsReserved(Group group)
        {
            if (group == null)
                return false;
            lock (Sync) return Reserved.ContainsKey(group);
        }

        public static bool IsReserved(GameBot bot) => IsReserved(bot?.Group);

        public static string RaidOf(Group group)
        {
            if (group == null)
                return null;
            lock (Sync) return Reserved.TryGetValue(group, out string raidId) ? raidId : null;
        }

        public static Group[] GroupsOf(string raidId)
        {
            lock (Sync) return Reserved.Where(p => p.Value == raidId).Select(p => p.Key).ToArray();
        }

        public static void Reserve(Group group, string raidId)
        {
            if (group == null || string.IsNullOrEmpty(raidId))
                return;
            lock (Sync) Reserved[group] = raidId;
        }

        /// <summary>Forgets the group; true when it was reserved.</summary>
        public static bool Drop(Group group)
        {
            if (group == null)
                return false;
            lock (Sync) return Reserved.Remove(group);
        }

        /// <summary>Forgets every reservation; for tests only.</summary>
        public static void ClearForTests()
        {
            lock (Sync) Reserved.Clear();
        }
    }
}
