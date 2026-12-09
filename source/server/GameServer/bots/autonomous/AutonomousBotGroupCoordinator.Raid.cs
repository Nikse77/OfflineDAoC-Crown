using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace DOL.GS;

/// <summary>
/// Owner 2026-12-07 (relic raid plan, recruitment choice b): the raid core takes whole existing groups out of their tasks
/// without disbanding them. Each keeps its members and leader and gets a fresh RvR task; the raid holds it until release.
/// </summary>
public static partial class AutonomousBotGroupCoordinator
{
    /// <summary>
    /// The groups a raid would take, or why it cannot: <see cref="Groups"/> is null when the realm has fewer than the wanted
    /// bots in eligible groups. <see cref="KingCompanions"/> is set when the King has no group and one is to be formed around him.
    /// </summary>
    public sealed record RaidRecruitment(eRealm Realm, Group[] Groups, int Available, int Target, GameBot King, GameBot[] KingCompanions);

    public const int RaidKingCompanionWindow = 64;

    /// <summary>A group the raid may take: at least four bots, all level-50 autonomous bots of the realm, no player, outside battlegrounds and PvE expeditions.</summary>
    private static bool IsRaidGroupCandidate(Group group, eRealm realm, out GameBot[] members)
    {
        members = [];
        if (group == null || RaidRoster.IsReserved(group) || AutonomousRealmRaid.GetView(group) != null)
            return false;
        var all = group.GetMembersInTheGroup();
        if (all.Any(member => member is not GameBot))
            return false;
        members = all.OfType<GameBot>().ToArray();
        return members.Length >= AutonomousRvrCoalition.MinimumGroupMembers &&
               members.All(bot => bot.Realm == realm && AutonomousRealmRaid.IsEligible(bot) && bot.PersistentRecord != null &&
                                  bot.CurrentRegion != null && !BattlegroundBrackets.IsBattlegroundRegion(bot.CurrentRegionID)) &&
               !(TryGetSession(group, out Session session) && session.Ending);
    }

    /// <summary>
    /// Owner 2026-12-08: a group in a fight or in a siege or defense is taken only when the free groups are not enough
    /// (albion-32bafd-184 was recruited in a fight and lost seven of eight at once). Called under Sync.
    /// </summary>
    private static bool IsBusyForRaid(Group group, GameBot[] members) =>
        members.Any(bot => bot.InCombat || bot.IsAttacking || (bot.Brain as DOL.AI.Brain.BotBrain)?.HasAggro == true) ||
        TryGetSession(group, out Session session) && session.ObjectiveKind == eAutonomousObjectiveKind.RvR &&
        AutonomousRvrEventLayer.IsEventForce(session.Id, GameLoop.GameLoopTime);

    /// <summary>Plans the raid's groups without changing anything: the King's group first, then the free groups, then the closest to the muster point.</summary>
    public static RaidRecruitment PlanRaidRecruitment(eRealm realm, ushort musterRegion, Vector3 musterPoint, int target)
    {
        GameBot king = RealmCrownTracker.Current?.King(realm);
        lock (Sync)
        {
            var candidates = new List<RaidRoster.Candidate>();
            GameBot[] kingCompanions = null;
            foreach (Group group in AutonomousBotRegistry.Snapshot().Select(bot => bot.Group).Where(g => g != null).Distinct())
            {
                if (!IsRaidGroupCandidate(group, realm, out GameBot[] members))
                    continue;
                GameBot leader = ChooseLeader(group, members) ?? members[0];
                ushort region = leader.CurrentRegionID;
                (int tier, double distance) = RaidRoster.RecruitPlace(region, new Vector2(leader.X, leader.Y), musterRegion,
                    new Vector2(musterPoint.X, musterPoint.Y), AutonomousFrontierTransport.HomeRegion(realm),
                    region is 1 or 100 or 200, AutonomousFrontierTransport.PorterPosition(realm, region, leader.X, leader.Y));
                candidates.Add(new RaidRoster.Candidate(group, members.Length, distance,
                    king != null && members.Contains(king), IsBusyForRaid(group, members), tier));
            }
            // D-A: a King without a group gets one formed around him from the free level-50 bots closest to him.
            if (king != null && king.IsAlive && king.Group == null && king.Realm == realm && AutonomousRealmRaid.IsEligible(king) &&
                !BattlegroundBrackets.IsBattlegroundRegion(king.CurrentRegionID))
            {
                kingCompanions = PlanKingCompanions(king);
                if (kingCompanions != null)
                    candidates.Add(new RaidRoster.Candidate(king, kingCompanions.Length + 1, 0, true));
            }
            RaidRoster.Candidate[] picked = RaidRoster.PickGroups(candidates, target, out int available);
            Group[] groups = picked?.Select(c => c.Key).OfType<Group>().ToArray();
            bool kingGroupPicked = picked?.Any(c => ReferenceEquals(c.Key, king) && kingCompanions != null) == true;
            return new RaidRecruitment(realm, groups, available, target, king, kingGroupPicked ? kingCompanions : null);
        }
    }

    /// <summary>Up to seven free level-50 bots near the King with the usual roles when possible, at least three; null when too few. Called under Sync.</summary>
    private static GameBot[] PlanKingCompanions(GameBot king)
    {
        GameBot[] pool = AutonomousBotRegistry.Snapshot().Where(b => b != king && b.Realm == king.Realm && b.Group == null &&
                b.IsAlive && AutonomousRealmRaid.IsEligible(b) && b.PersistentRecord != null && b.CurrentRegion != null &&
                !BattlegroundBrackets.IsBattlegroundRegion(b.CurrentRegionID) && !AutonomousRealmRaid.IsReserved(b))
            .OrderBy(b => ForcedRecruitDistance(b.CurrentRegionID, b.X, b.Y, king.CurrentRegionID, new Vector3(king.X, king.Y, king.Z)))
            .Take(RaidKingCompanionWindow).ToArray();
        if (TryBuildPveRoster(king, pool, out GameBot[] others, out _))
            return others;
        return pool.Length >= AutonomousRvrCoalition.MinimumGroupMembers - 1 ? pool.Take(7).ToArray() : null;
    }

    /// <summary>
    /// Takes the planned groups out of their tasks for the raid, without disbanding them. Every new task is built first:
    /// if one cannot be, nothing changes and the reason says so.
    /// </summary>
    public static bool CommitRaidRecruitment(string raidId, RaidRecruitment plan, out string reason)
    {
        reason = null;
        if (plan?.Groups == null || string.IsNullOrEmpty(raidId))
        {
            reason = "No recruitment plan.";
            return false;
        }
        lock (Sync)
        {
            var fresh = new List<(Group Group, GameBot[] Members, Session Session)>();
            foreach (Group group in plan.Groups)
            {
                if (!IsRaidGroupCandidate(group, plan.Realm, out GameBot[] members))
                {
                    reason = "A planned group changed before the call. Nothing was reassigned; please retry.";
                    return false;
                }
                // Owner 2026-12-07 (C4e): the King leads his group, so the army (whose organizer is his group) follows him.
                GameBot leader = plan.King is { IsAlive: true } king && members.Contains(king) ? king : ChooseLeader(group, members) ?? members[0];
                Session session = NewSession(group, leader, members.Length, eAutonomousObjectiveKind.RvR);
                if (session == null)
                {
                    reason = "A planned group has no valid meeting point. Nothing was reassigned; please retry.";
                    return false;
                }
                fresh.Add((group, members, session));
            }
            if (plan.KingCompanions != null)
            {
                GameBot[] members = new[] { plan.King }.Concat(plan.KingCompanions).ToArray();
                if (members.Any(b => b.Group != null || !b.IsAlive || AutonomousRealmRaid.IsReserved(b)))
                {
                    reason = "The King's companions changed before the call. Nothing was reassigned; please retry.";
                    return false;
                }
                var kingGroup = new Group(plan.King);
                GroupMgr.AddGroup(kingGroup);
                foreach (GameBot bot in members)
                    kingGroup.AddMember(bot);
                Session session = kingGroup.MemberCount == members.Length
                    ? NewSession(kingGroup, plan.King, members.Length, eAutonomousObjectiveKind.RvR) : null;
                if (session == null)
                {
                    kingGroup.DisbandGroup();
                    reason = "No group could be formed around the King. Nothing was reassigned; please retry.";
                    return false;
                }
                fresh.Add((kingGroup, members, session));
            }
            foreach ((Group group, GameBot[] members, Session session) in fresh)
                SwapToRaidSession(raidId, group, members, session, "Relic raid: called to the muster");
            Log.Info($"RAID_RECRUITED raid={raidId} groups={fresh.Count} bots={fresh.Sum(f => f.Members.Length)} target={plan.Target} " +
                     $"king=\"{plan.King?.Name}\" kingGroupFormed={plan.KingCompanions != null}");
            return true;
        }
    }

    /// <summary>The raid's groups as siege forces (session id and bot count), the King's group first.</summary>
    public static (string ForceId, int Members)[] RaidForces(string raidId, GameBot king)
    {
        lock (Sync)
            return RaidRoster.GroupsOf(raidId)
                .Select(group => (Group: group, Session: Sessions.TryGetValue(group, out Session s) ? s : null, Members: BotMembers(group)))
                .Where(entry => entry.Session != null && entry.Members.Length > 0)
                .OrderByDescending(entry => king != null && entry.Members.Contains(king))
                .Select(entry => (entry.Session.Id, entry.Members.Length)).ToArray();
    }

    /// <summary>
    /// Owner 2026-12-08: the raid's forces around the relic carrier: its own group, and every group whose living leader stands in
    /// the carrier's region within <paramref name="radius"/> of it (RelicRaid.AroundCarrier).
    /// </summary>
    public static string[] RaidForcesAround(string raidId, GameLiving carrier, float radius)
    {
        if (carrier == null)
            return [];
        lock (Sync)
            return RaidRoster.GroupsOf(raidId)
                .Where(group => Sessions.ContainsKey(group))
                .Where(group => group.LivingLeader is GameLiving leader && RelicRaid.AroundCarrier(group == carrier.Group,
                    leader.CurrentRegionID == carrier.CurrentRegionID, leader.GetDistanceTo(carrier), radius))
                .Select(group => Sessions[group].Id).ToArray();
    }

    /// <summary>
    /// Owner 2026-12-08: "il suo gruppo entra nel raid". A bot outside the raid that takes the raid's relic brings its whole group into
    /// the raid, with itself as the leader: a raid session (new force id), reserved like a recruited group. Not a group already in a
    /// raid or a realm raid, nor one with a player. Returns the force and its bot count, or null with the reason.
    /// </summary>
    public static (string ForceId, int Members)? JoinCarrierGroup(string raidId, GameBot carrier, out string reason)
    {
        reason = null;
        lock (Sync)
        {
            Group group = carrier?.Group;
            if (group == null) { reason = "the carrier has no group"; return null; }
            if (RaidRoster.IsReserved(group)) { reason = "its group is already in a raid"; return null; }
            if (AutonomousRealmRaid.GetView(group) != null) { reason = "its group is in a realm raid"; return null; }
            var all = group.GetMembersInTheGroup();
            if (all.Any(member => member is not GameBot)) { reason = "a player is in its group"; return null; }
            GameBot[] members = all.OfType<GameBot>().ToArray();
            Session session = NewSession(group, carrier, members.Length, eAutonomousObjectiveKind.RvR);
            if (session == null) { reason = "no meeting point for its group"; return null; }
            SwapToRaidSession(raidId, group, members, session, "Relic raid: the relic carrier's group joins");
            return (session.Id, members.Length);
        }
    }

    /// <summary>Releases the raid group whose task is this siege force (a group missing at a muster).</summary>
    public static void ReleaseRaidForce(string forceId, string reason)
    {
        Group group;
        lock (Sync)
            group = Sessions.FirstOrDefault(pair => pair.Value.Id == forceId && RaidRoster.IsReserved(pair.Key)).Key;
        if (group != null)
            ReleaseRaidGroup(group, reason);
    }

    /// <summary>Gives a raid group back to ordinary RvR life with a fresh task, without disbanding it.</summary>
    public static void ReleaseRaidGroup(Group group, string reason)
    {
        lock (Sync)
        {
            string raidId = RaidRoster.RaidOf(group);
            if (!RaidRoster.Drop(group))
                return;
            GameBot[] members = BotMembers(group);
            Sessions.TryGetValue(group, out Session old);
            Session session = members.Length >= 2 ? NewSession(group, ChooseLeader(group, members) ?? members[0], members.Length, eAutonomousObjectiveKind.RvR) : null;
            if (session == null)
            {
                if (old != null)
                    FinishGroupTask(old, $"Released by the raid ({reason}); no new task could be built");
                return;
            }
            if (old != null)
            {
                old.Ending = true;
                AutonomousRvrEventLayer.RemoveForce(old.Id);
            }
            Sessions[group] = session;
            foreach (GameBot bot in members)
                AutonomousObjectiveAssignments.AssignRvrAfterRaid(bot, reason);
            WriteSessionMetadata(session, members);
            Log.Info($"RAID_GROUP_RELEASED raid={raidId} group={session.Id} size={members.Length} reason=\"{reason}\"");
        }
    }

    /// <summary>Replaces the group's task by the raid's, keeping the group. Called under Sync.</summary>
    private static void SwapToRaidSession(string raidId, Group group, GameBot[] members, Session session, string phase)
    {
        if (Sessions.TryGetValue(group, out Session old))
        {
            old.Ending = true;
            if (old.ObjectiveKind == eAutonomousObjectiveKind.RvR)
                AutonomousRvrEventLayer.RemoveForce(old.Id);
        }
        AutonomousDefensivePull.Cancel(group);
        foreach (GameBot bot in members)
        {
            AutonomousRvrEventLayer.RemoveForce($"rvr-{bot.DatabaseID}");
            AutonomousObjectiveAssignments.AssignRaid(bot, raidId, phase);
        }
        Sessions[group] = session;
        if (session.Leader != null && group.LivingLeader != session.Leader)
            group.MakeLeader(session.Leader);
        RaidRoster.Reserve(group, raidId);
        WriteSessionMetadata(session, members);
        Log.Info($"RAID_GROUP_RECRUITED raid={raidId} group={session.Id} previous={old?.Id} previousObjective={old?.ObjectiveKind} " +
                 $"size={members.Length} leader=\"{session.Leader?.Name}\" members={string.Join(',', members.Select(b => b.Name))}");
    }
}
