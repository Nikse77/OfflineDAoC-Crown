using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS;

/// <summary>
/// Owner 2026-11-01: the faction chat belongs to the RvR group leaders now. A force committed to a live event
/// announces, once per change of plan and in its leader's own voice, what it is about to do; the ambient bot chatter
/// that used to fill the channel is gone (<see cref="AutonomousBotChatCoordinator"/>) and the realm herald still
/// carries world news (<c>RealmEventNotices</c>).
///
/// Owner 2026-12-10: many forces of one realm follow the same plan, so the announcer groups them by realm, intent and
/// target. One leader speaks for the whole objective, an attacking force is preferred, and the same objective is not
/// repeated for ten minutes.
///
/// Nothing here invents an objective: the text is a rendering of <see cref="AutonomousRvrEventLayer.Plan"/>, the same
/// plan the bots actually follow, so a line cannot promise a keep the force will not march on.
/// </summary>
public static class AutonomousRvrChatAnnouncer
{
    /// <summary>At most one line per realm this often, so two different objectives do not arrive together.</summary>
    private const int RealmIntervalMilliseconds = 120_000;

    /// <summary>The same objective is not announced again for ten minutes, even by another force.</summary>
    private const int PlanIntervalMilliseconds = 10 * 60_000;

    private static readonly object Sync = new();
    private static readonly Dictionary<eRealm, long> LastRealmAnnouncement = new();
    private static readonly Dictionary<string, long> LastPlanAnnouncement = new(StringComparer.Ordinal);

    /// <summary>Called once per population turn, after the group coordinator has published its directives.</summary>
    public static void Tick()
    {
        long now = GameLoop.GameLoopTime;
        List<(string ForceId, eRealm Realm)> forces = AutonomousRvrEventLayer.ActiveForces(now);
        if (forces.Count == 0)
            return;

        Dictionary<string, Candidate> candidates = SelectCandidates(forces, now);
        if (candidates.Count == 0)
            return;

        var due = new List<Candidate>();
        lock (Sync)
        {
            Prune(now);
            foreach (Candidate candidate in candidates.Values
                         .OrderBy(candidate => candidate.Realm)
                         .ThenBy(candidate => candidate.PlanKey, StringComparer.Ordinal))
            {
                if (!IsDue(now, LastRealm(candidate.Realm), LastPlan(candidate.PlanKey)))
                    continue;

                LastRealmAnnouncement[candidate.Realm] = now;
                LastPlanAnnouncement[candidate.PlanKey] = now;
                due.Add(candidate);
            }
        }

        foreach (Candidate candidate in due)
            AutonomousBotChatCoordinator.BroadcastFaction(candidate.Leader.Name, candidate.Realm, candidate.Text,
                timestamp: true);
    }

    /// <summary>
    /// One candidate per realm, intent and target. A force can hold both an attacker and a defender slot in two
    /// events; the first line stands. The preferred leader is the one who will speak for the whole objective.
    /// </summary>
    private static Dictionary<string, Candidate> SelectCandidates(List<(string ForceId, eRealm Realm)> forces,
        long now)
    {
        var candidates = new Dictionary<string, Candidate>(StringComparer.Ordinal);
        HashSet<string> seenForces = new(StringComparer.Ordinal);
        foreach ((string forceId, eRealm realm) in forces)
        {
            if (string.IsNullOrEmpty(forceId) || !seenForces.Add(forceId))
                continue;

            AutonomousRvrEventLayer.Plan plan = AutonomousRvrEventLayer.KeepPlan(forceId, realm, now);
            if (plan == null)
                continue;

            string text = Compose(plan);
            if (text == null)
                continue;

            GameBot leader = AutonomousBotGroupCoordinator.LeaderOfGroup(forceId);
            if (leader?.IsAlive != true || leader.ObjectState != GameObject.eObjectState.Active)
                continue;

            string planKey = PlanKey(realm, plan);
            var candidate = new Candidate(forceId, realm, planKey, leader, text,
                AutonomousRvrEventLayer.IsAttackingForce(forceId, realm, now),
                AutonomousBotGroupCoordinator.GroupSizeOf(forceId));

            if (!candidates.TryGetValue(planKey, out Candidate current) || Prefer(candidate, current))
                candidates[planKey] = candidate;
        }
        return candidates;
    }

    /// <summary>True when both the realm floor and the objective cooldown have elapsed.</summary>
    public static bool IsDue(long now, long lastRealmAnnouncement, long lastPlanAnnouncement) =>
        Elapsed(now, lastRealmAnnouncement, RealmIntervalMilliseconds) &&
        Elapsed(now, lastPlanAnnouncement, PlanIntervalMilliseconds);

    /// <summary>The coalescing key: one objective for one realm, whatever force follows it.</summary>
    public static string PlanKey(eRealm realm, AutonomousRvrEventLayer.Plan plan) =>
        $"{(int)realm}|{plan.Intent}|{plan.TargetId}";

    /// <summary>An attacking force speaks first; otherwise the largest group; ties stay deterministic.</summary>
    public static bool Prefer(
        bool candidateAttacking, int candidateMembers, string candidateForceId,
        bool currentAttacking, int currentMembers, string currentForceId)
    {
        if (candidateAttacking != currentAttacking)
            return candidateAttacking;
        if (candidateMembers != currentMembers)
            return candidateMembers > currentMembers;
        return string.CompareOrdinal(candidateForceId, currentForceId) < 0;
    }

    private static bool Prefer(Candidate candidate, Candidate current) =>
        Prefer(candidate.IsAttacking, candidate.MemberCount, candidate.ForceId,
            current.IsAttacking, current.MemberCount, current.ForceId);

    private static bool Elapsed(long now, long last, int interval) =>
        last == long.MinValue || now - last >= interval;

    private static long LastRealm(eRealm realm) =>
        LastRealmAnnouncement.TryGetValue(realm, out long tick) ? tick : long.MinValue;

    private static long LastPlan(string planKey) =>
        LastPlanAnnouncement.TryGetValue(planKey, out long tick) ? tick : long.MinValue;

    /// <summary>Drops objectives whose cooldown is over, so relic-carrier targets do not accumulate forever.</summary>
    private static void Prune(long now)
    {
        var stale = new List<string>();
        foreach (KeyValuePair<string, long> pair in LastPlanAnnouncement)
            if (now - pair.Value >= PlanIntervalMilliseconds)
                stale.Add(pair.Key);
        foreach (string key in stale)
            LastPlanAnnouncement.Remove(key);
    }

    /// <summary>
    /// One line per intent a follower can act on. Owner 2026-11-19: a patrol is not announced at all (null).
    /// </summary>
    public static string Compose(AutonomousRvrEventLayer.Plan plan)
    {
        string place = AutonomousRvrEventLayer.Place(plan.Name);
        if (string.IsNullOrWhiteSpace(place))
            return null;

        return plan.Intent switch
        {
            AutonomousRvrEventLayer.Intent.AssaultKeep =>
                $"We are forming up for an assault on {place} - join us at the rally.",
            AutonomousRvrEventLayer.Intent.AssaultRelicKeep =>
                $"We are going for the relic at {place} - the force is gathering.",
            AutonomousRvrEventLayer.Intent.DefendEvent =>
                $"We are moving to defend {place}.",
            AutonomousRvrEventLayer.Intent.HuntEnemy =>
                $"We are hunting the enemy force near {place}.",
            _ => null,
        };
    }

    private sealed record Candidate(
        string ForceId, eRealm Realm, string PlanKey, GameBot Leader, string Text,
        bool IsAttacking, int MemberCount);
}
