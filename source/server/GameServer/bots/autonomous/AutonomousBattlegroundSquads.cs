using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading;
using DOL.Logging;

namespace DOL.GS;

/// <summary>
/// Owner 2026-10-27 / 2026-11-27: gamebots on a battleground tour form parties that roam the field or assault the central
/// keep together. A non-stealth bot enters alone, waits at its portal keep and joins an active party or opens a new one;
/// the first waiting bot starts a five-minute muster, after which the party sets out with the members it has (even one).
/// These parties are not coordinator sessions: AutonomousBotGroupCoordinator.Pulse leaves them alone. They use the same
/// formation and the same 600/300 group-travel helper as the frontier parties. A released casualty waits at the portal
/// keep and the party comes back for it; a member that leaves the battleground leaves the party first.
/// </summary>
public static class AutonomousBattlegroundSquads
{
    private static readonly Logger Log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

    public const int MinimumSize = 3;
    public const int MaximumSize = 8;
    public const int GroupSize = 8;
    public const int GatherRadius = 2_500;

    /// <summary>The first waiting bot opens the party; after this the party may leave with the members it has.</summary>
    public const long MusterMilliseconds = 5 * 60_000;

    private const long PassMilliseconds = 10_000;

    private sealed class Squad
    {
        public required string Id { get; init; }
        public required ushort RegionId { get; init; }
        public required eRealm Realm { get; init; }
        public GameBot Leader;
        public long MusterStartedTick;
        public bool Departed;
        public bool Fetching;
    }

    private static readonly ConcurrentDictionary<Group, Squad> Squads = new();
    private static long _nextPassTick;
    private static int _running;
    private static int _nextSquadNumber;

    // Owner 2026-10-27: party members do not scatter, and regroup when they have. A member lets a target go once it
    // is further than this from the leader (unless it is fighting that member)...
    public const int ChaseLeash = 1_800;
    // ...and the portal regroup completes once every member is this close to the leader.
    public const int RegroupRadius = 1_200;

    public static bool Owns(Group group) => group != null && Squads.ContainsKey(group);

    /// <summary>Owner 2026-11-27: a wait that belongs to the battleground party. The frontier pass must leave it
    /// alone: it is a squad member's wait or a newcomer's at the portal keep, not a frontier casualty's.</summary>
    public static bool OwnsWait(bool ownedSquad, bool noSquad, bool battlegroundDuty) =>
        ownedSquad || noSquad && battlegroundDuty;

    /// <summary>A battleground wait carries its own mark; a frontier casualty's wait does not.</summary>
    public static bool IsBattlegroundWaitMarked(long waitSinceTick, bool fromRelease) =>
        waitSinceTick > 0 || fromRelease;

    public static bool BeyondReach(bool targetFightsMe, bool leaderNear, int targetToLeader) =>
        !targetFightsMe && leaderNear && targetToLeader > ChaseLeash;

    /// <summary>True when a party member should let <paramref name="target"/> go: it is too far from the leader.</summary>
    public static bool BeyondSquadReach(GameBot bot, GameLiving target)
    {
        GameBot leader = LeaderOf(bot);
        if (leader == null || leader == bot || target == null || target.CurrentRegionID != bot.CurrentRegionID)
            return false;
        return BeyondReach(target.TargetObject == bot,
            leader.IsAlive && leader.CurrentRegionID == bot.CurrentRegionID, (int)leader.GetDistanceTo(target));
    }

    // Owner 2026-10-27: a real regroup. When half of the other members or more are down, out of the battleground or
    // back at the realm's portal keep (released there), the whole party falls back to the portal keep and sets out
    // again together once everyone is alive, there and rested.
    public const int PortalRadius = 1_500;
    // Owner 2026-11-27: where the leader and a waiting member stop at the portal keep. It must stay well inside
    // RegroupRadius (1,200): stopping at PortalRadius (1,500) while the fetch needs 1,200 could never complete.
    public const int PortalArrivalRadius = 400;

    public static bool ShouldRegroupAtPortal(int downOrBack, int otherMembers) =>
        otherMembers > 0 && downOrBack * 2 >= otherMembers;

    public static bool NeedsPortalRegroup(GameBot leader, Vector2 portal)
    {
        if (leader?.Group == null || LeaderOf(leader) != leader) return false;
        GameBot[] others = Members(leader.Group).Where(member => member != leader).ToArray();
        int downOrBack = others.Count(member => !member.IsAlive || member.CurrentRegionID != leader.CurrentRegionID ||
            Vector2.DistanceSquared(new(member.X, member.Y), portal) <= (float)PortalRadius * PortalRadius);
        return ShouldRegroupAtPortal(downOrBack, others.Length);
    }

    /// <summary>Everyone is alive, beside the leader and fully recovered: the party can set out again.</summary>
    public static bool PortalRegroupComplete(GameBot leader) =>
        leader?.Group != null && Members(leader.Group).Length > 0 && Members(leader.Group).All(member => member.IsAlive &&
            member.CurrentRegionID == leader.CurrentRegionID && leader.IsWithinRadius(member, RegroupRadius) &&
            AutonomousRestPolicy.IsFullyRecovered(member.HealthPercent, member.ManaPercent, member.EndurancePercent, member.MaxMana > 0));

    /// <summary>The leader of the bot's battleground party, or null when it is not in one.</summary>
    public static GameBot LeaderOf(GameBot bot) =>
        bot?.Group != null && Squads.TryGetValue(bot.Group, out Squad squad) ? squad.Leader : null;

    public static bool IsMustering(GameBot bot) =>
        SquadOf(bot) is { Departed: false };

    public static bool HasDeparted(GameBot bot) =>
        SquadOf(bot) is { Departed: true };

    public static bool IsFetching(GameBot bot) =>
        SquadOf(bot) is { Fetching: true };

    public static bool AnyWaiting(Group group) =>
        group != null && Members(group).Any(member => member.WaitingAtFrontierKeep);

    public static bool AnyWaitingFromRelease(Group group) =>
        group != null && Members(group).Any(member => member.WaitingAtFrontierKeep && member.BattlegroundWaitFromRelease);

    /// <summary>Owner 2026-11-27: a whole party, including a party of one, was defeated and released.
    /// For this party the current assault is over; it does not wait for the realm's call to end.</summary>
    public static bool IsWholePartyDefeated(Group group)
    {
        GameBot[] members = Members(group);
        return WholePartyDefeated(members.Length,
            members.Count(member => member.IsAlive &&
                !(member.WaitingAtFrontierKeep && member.BattlegroundWaitFromRelease)));
    }

    /// <summary>Owner 2026-11-27: pure form of <see cref="IsWholePartyDefeated"/>.</summary>
    public static bool WholePartyDefeated(int members, int stillStanding) => members > 0 && stillStanding == 0;

    /// <summary>Owner 2026-11-27: a wiped party starts its fetch even during the realm's call; every other
    /// released casualty keeps the old wait.</summary>
    public static bool CanStartFetchDuringCall(bool releaseWaiting, bool wholePartyDefeated, bool assaultCalled) =>
        !releaseWaiting || wholePartyDefeated || !assaultCalled;

    public static bool NeedsFetch(GameBot leader) =>
        SquadOf(leader) is { Departed: true, Fetching: false } && AnyWaiting(leader.Group);

    public static bool MusterElapsed(GameBot bot, long now) =>
        SquadOf(bot) is { Departed: false } squad && now >= squad.MusterStartedTick + MusterMilliseconds;

    /// <summary>Every current member is alive and at the portal keep: a party never leaves without all its members.</summary>
    public static bool AllMembersAtPortal(GameBot leader, Vector2 portal)
    {
        GameBot[] members = Members(leader?.Group);
        return members.Length > 0 && members.All(member => member.IsAlive &&
            member.CurrentRegionID == leader.CurrentRegionID &&
            Vector2.DistanceSquared(new(member.X, member.Y), portal) <= (float)PortalRadius * PortalRadius);
    }

    /// <summary>Pure departure rule: five minutes, every member at the portal, and everyone recovered.</summary>
    public static bool MusterFinished(bool departed, long formedTick, long now, bool allAtPortal, bool recovered) =>
        !departed && formedTick > 0 && now - formedTick >= MusterMilliseconds && allAtPortal && recovered;

    /// <summary>Owner 2026-11-27: the tour ends only when its assignment expired or the level has no bracket left.
    /// A level-up that changes bracket, or a walk to the portal keep, is not the end of the battleground tour.</summary>
    public static bool EndsTour(bool activeAssignment, bool levelHasBracket) =>
        !activeAssignment || !levelHasBracket;

    /// <summary>Owner 2026-11-27: the solo rush back to an assault call skips rest; a party at the portal does not,
    /// because its departure and fetch wait for full recovery.</summary>
    public static bool SkipsPortalRestDuringAssault(bool assaultCalled, bool waitingForParty) =>
        assaultCalled && !waitingForParty;

    public static bool ReadyToDepart(GameBot leader, Vector2 portal, long now) =>
        IsMustering(leader) && MusterFinished(false, SquadOf(leader)?.MusterStartedTick ?? 0, now,
            AllMembersAtPortal(leader, portal), PortalRegroupComplete(leader));

    public static bool FetchReady(GameBot leader) =>
        IsFetching(leader) && PortalRegroupComplete(leader);

    public static void Depart(GameBot leader)
    {
        if (SquadOf(leader) is not { Departed: false } squad)
            return;
        squad.Departed = true;
        squad.Fetching = false;
        ClearWaiting(leader.Group, "group-departure");
        Log.Info($"BG_SQUAD_DEPARTED squad={squad.Id} leader=\"{leader.Name}\" members={Members(leader.Group).Length}");
    }

    public static void BeginFetch(GameBot leader)
    {
        if (SquadOf(leader) is not { Departed: true, Fetching: false } squad)
            return;
        squad.Fetching = true;
        Log.Info($"BG_SQUAD_FETCH squad={squad.Id} leader=\"{leader.Name}\" waiting={WaitingMembers(leader.Group).Length}");
    }

    public static void CompleteFetch(GameBot leader)
    {
        if (SquadOf(leader) is not { Fetching: true } squad)
            return;
        squad.Fetching = false;
        squad.Departed = true;
        ClearWaiting(leader.Group, "group-pickup");
        Log.Info($"BG_SQUAD_PICKUP squad={squad.Id} leader=\"{leader.Name}\" members={Members(leader.Group).Length}");
    }

    private static Squad SquadOf(GameBot bot) =>
        bot?.Group != null && Squads.TryGetValue(bot.Group, out Squad squad) ? squad : null;

    private static GameBot[] Members(Group group) => group?.GetMembersInTheGroup().OfType<GameBot>().ToArray() ?? [];

    private static GameBot[] WaitingMembers(Group group) => Members(group).Where(member => member.WaitingAtFrontierKeep).ToArray();

    private static void ClearWaiting(Group group, string how)
    {
        foreach (GameBot member in WaitingMembers(group))
            member.CompleteBattlegroundPickup(how);
    }

    private static void MarkWaiting(GameBot member, string reason)
    {
        if (member != null && !member.WaitingAtFrontierKeep)
            member.BeginBattlegroundWait(reason);
    }

    /// <summary>
    /// Splits bots (by position) into parties: each one takes the nearest others within <paramref name="radius"/>, up
    /// to <paramref name="maximum"/>, and forms only with at least <paramref name="minimum"/>. Used by the pure squad
    /// test; the live battleground parties use the five-minute muster below.
    /// </summary>
    public static List<int[]> PlanSquads(IReadOnlyList<Vector3> positions, int minimum, int maximum, float radius,
        IReadOnlyList<AutonomousRvrRoster.Role> roles = null)
    {
        var squads = new List<int[]>();
        var free = new List<int>(Enumerable.Range(0, positions.Count));
        eRealm realm = roles != null && roles.Any(role => role.HasFlag(AutonomousRvrRoster.Role.Mender))
            ? eRealm.Midgard : eRealm.Albion;
        while (free.Count >= minimum)
        {
            int leader = free[0];
            free.RemoveAt(0);
            int[] near = free
                .Where(index => Vector3.DistanceSquared(positions[index], positions[leader]) <= radius * radius)
                .OrderBy(index => Vector3.DistanceSquared(positions[index], positions[leader]))
                .ToArray();
            int[] mates = roles == null || near.Length <= maximum - 1
                ? near.Take(maximum - 1).ToArray()
                : AutonomousRvrRoster.Select(roles[leader], near.Select(index => roles[index]).ToArray(), maximum - 1, realm)
                    .Select(pick => near[pick]).ToArray();
            if (mates.Length + 1 < minimum) continue;
            foreach (int mate in mates) free.Remove(mate);
            squads.Add(new[] { leader }.Concat(mates).ToArray());
        }
        return squads;
    }

    /// <summary>A bot that may be in a battleground party: non-stealth, in its bracket, on an active BG tour.</summary>
    public static bool CanServe(GameBot bot, ushort regionId, DateTime utcNow) =>
        bot != null && bot.IsAutonomousWorldBot && !bot.IsTemporaryGroupHelper && !bot.IsPlayerLedGroup &&
        bot.ObjectState == GameObject.eObjectState.Active && bot.CharacterClass != null &&
        !AutonomousRvrFormation.IsSoloStealth((eCharacterClass)bot.CharacterClass.ID) &&
        bot.CurrentRegionID == regionId && BattlegroundBrackets.ForRegion(regionId) is { } bracket &&
        BattlegroundBrackets.Allows(bracket, bot.Level) &&
        AutonomousObjectiveAssignments.Is(bot, eAutonomousObjectiveKind.Battleground) &&
        AutonomousObjectiveAssignments.HasActivePveAssignment(bot.PersistentRecord, utcNow);

    /// <summary>Called from the coordinator's population phase; one pass every ten seconds.</summary>
    public static void Pulse(long now)
    {
        if (now < Interlocked.Read(ref _nextPassTick) || Interlocked.Exchange(ref _running, 1) == 1) return;
        try
        {
            Interlocked.Exchange(ref _nextPassTick, now + PassMilliseconds);
            DateTime utcNow = DateTime.UtcNow;
            Maintain(utcNow);
            Form(utcNow);
            AutonomousBattlegroundWave.MaintainCalls();
        }
        catch (Exception exception)
        {
            Log.Error("Battleground party maintenance failed; it will retry on the next pass.", exception);
        }
        finally
        {
            Interlocked.Exchange(ref _running, 0);
        }
    }

    private static void Maintain(DateTime utcNow)
    {
        foreach ((Group group, Squad squad) in Squads.ToArray())
        {
            foreach (GameBot member in Members(group).Where(member => !CanServe(member, squad.RegionId, utcNow)))
            {
                bool endTour = member.IsAutonomousWorldBot && !member.IsTemporaryGroupHelper && !member.IsPlayerLedGroup &&
                    member.ObjectState == GameObject.eObjectState.Active && member.CharacterClass != null &&
                    !AutonomousRvrFormation.IsSoloStealth((eCharacterClass)member.CharacterClass.ID) &&
                    AutonomousObjectiveAssignments.Is(member, eAutonomousObjectiveKind.Battleground) &&
                    EndsTour(AutonomousObjectiveAssignments.HasActivePveAssignment(member.PersistentRecord, utcNow),
                        BattlegroundBrackets.LevelHasBracket(member.Level));
                RemoveMember(group, squad, member, "no longer serves");
                if (endTour && member.Group == null)
                    AutonomousObjectiveAssignments.EndBattlegroundTour(member, "Battleground tour ended");
            }

            GameBot[] members = Members(group);
            if (members.Length == 0)
            {
                Squads.TryRemove(group, out _);
                continue;
            }

            if (squad.Leader == null || squad.Leader.Group != group)
            {
                GameBot leader = ChooseLeader(members.Where(member => member.IsAlive)) ?? members.FirstOrDefault();
                SetLeader(group, squad, leader);
            }
            else if (!squad.Leader.IsAlive)
            {
                // Owner 2026-11-27: the frontier succession: a living comrade in the leader's death region takes over;
                // when none exists the leader was the last to fall, keeps the role through its release and leads the
                // party out of the portal keep again.
                GameBot successor = ChooseSuccessor(squad, members);
                if (successor != null)
                    SetLeader(group, squad, successor);
            }
            if (squad.Leader != null && squad.Leader.Group == group && group.LivingLeader != squad.Leader)
                group.MakeLeader(squad.Leader);
        }
    }

    /// <summary>Owner 2026-11-27: a bot that must leave the battleground leaves its party first; the party goes on.</summary>
    public static void Leave(GameBot bot, string reason)
    {
        if (SquadOf(bot) is not { } squad)
            return;
        RemoveMember(bot.Group, squad, bot, reason);
    }

    private static void RemoveMember(Group group, Squad squad, GameBot member, string reason)
    {
        bool wasLeader = squad.Leader == member;
        member.CompleteBattlegroundPickup("left-party");
        if (group.RemoveMember(member))
            Log.Info($"BG_SQUAD_MEMBER_LEFT squad={squad.Id} bot=\"{member.Name}\" reason=\"{reason}\"");
        GameBot[] remaining = Members(group);
        if (remaining.Length == 0)
        {
            Squads.TryRemove(group, out _);
            return;
        }
        if (wasLeader)
            SetLeader(group, squad, ChooseLeader(remaining.Where(other => other.IsAlive)) ?? remaining.FirstOrDefault());
    }

    private static void SetLeader(Group group, Squad squad, GameBot leader)
    {
        if (leader == null || leader == squad.Leader && group.LivingLeader == leader)
            return;
        squad.Leader = leader;
        group.MakeLeader(leader);
        Log.Info($"BG_SQUAD_LEADER squad={squad.Id} leader=\"{leader.Name}\"");
    }

    private static GameBot ChooseSuccessor(Squad squad, GameBot[] members)
    {
        GameBot lost = squad.Leader;
        if (lost == null)
            return ChooseLeader(members.Where(member => member.IsAlive));
        ushort region = lost.DeathRegionId;
        Point3D death = AutonomousBotGroupCoordinator.DeathPoint(lost.DeathLocation, lost.X, lost.Y, lost.Z);
        GameBot[] candidates = members
            .Where(member => member != lost &&
                AutonomousBotGroupCoordinator.MaySucceedInZone(region, member.CurrentRegionID, member.IsAlive,
                    member.WaitingAtFrontierKeep))
            .ToArray();
        if (candidates.Length == 0)
            return null;
        return candidates
            .OrderBy(member => Vector3.DistanceSquared(new Vector3(member.X, member.Y, member.Z),
                new Vector3(death.X, death.Y, death.Z)))
            .First();
    }

    /// <summary>
    /// The member that leads the assaults: not a pure healer (Cleric, Druid, Healer) when another is there, and the
    /// one nearest the others.
    /// </summary>
    private static GameBot ChooseLeader(IEnumerable<GameBot> candidates)
    {
        GameBot[] bots = candidates.ToArray();
        if (bots.Length == 0) return null;
        Vector3 center = new((float)bots.Average(m => m.X), (float)bots.Average(m => m.Y), (float)bots.Average(m => m.Z));
        return bots
            .OrderBy(m => m.CharacterClass != null &&
                          BotPartyRoles.For((eCharacterClass)m.CharacterClass.ID) == BotPartyRole.Support ? 1 : 0)
            .ThenBy(m => Vector3.DistanceSquared(new(m.X, m.Y, m.Z), center))
            .First();
    }

    private static void Form(DateTime utcNow)
    {
        var candidates = AutonomousBotRegistry.Snapshot()
            .Where(bot => bot.IsAlive && bot.Group == null && !bot.InCombat && !bot.IsAttacking &&
                          !bot.IsReturningAfterRelease && BattlegroundBrackets.IsBattlegroundRegion(bot.CurrentRegionID) &&
                          !AutonomousRealmRaid.IsReserved(bot) && CanServe(bot, bot.CurrentRegionID, utcNow))
            .GroupBy(bot => (bot.CurrentRegionID, bot.Realm))
            .ToArray();
        foreach (var side in candidates)
        {
            List<GameBot> free = side.OrderBy(_ => Random.Shared.Next()).ToList();
            // Active parties first: a newcomer joins the nearest one with room, including a party of one that has
            // already set out. It waits at the portal keep until its leader comes back for it.
            foreach (GameBot bot in free.ToArray())
            {
                GameBot leader = FindJoinableLeader(bot);
                if (leader == null)
                    continue;
                if (leader.Group.AddMember(bot))
                {
                    MarkWaiting(bot, "Waiting at the portal keep for its party");
                    Log.Info($"BG_SQUAD_JOINED squad={SquadOf(leader)?.Id} bot=\"{bot.Name}\" leader=\"{leader.Name}\"");
                    free.Remove(bot);
                }
            }
            // No active party with room: the waiting bots open a new one. The first bot starts the five-minute
            // muster; there is no minimum size and even a single bot remains a joinable party.
            while (free.Count > 0)
            {
                GameBot leader = ChooseLeader(free);
                if (leader == null)
                    break;
                long waitingSince = free
                    .Where(bot => bot.BattlegroundWaitSinceTick > 0)
                    .Select(bot => bot.BattlegroundWaitSinceTick)
                    .DefaultIfEmpty(GameLoop.GameLoopTime)
                    .Min();
                Squad squad = CreateSquad(side.Key.CurrentRegionID, side.Key.Realm, leader, waitingSince);
                if (squad == null)
                    break;
                free.Remove(leader);
                MarkWaiting(leader, "Waiting at the portal keep for its party");
                int joined = 1;
                foreach (GameBot member in free.ToArray())
                {
                    if (joined >= GroupSize)
                        break;
                    if (!leader.Group.AddMember(member))
                        continue;
                    MarkWaiting(member, "Waiting at the portal keep for its party");
                    free.Remove(member);
                    joined++;
                }
                Log.Info($"BG_SQUAD_FORMED squad={squad.Id} battleground={BattlegroundBrackets.ForRegion(side.Key.CurrentRegionID)?.Name} " +
                         $"realm={GlobalConstants.RealmToName(side.Key.Realm)} size={joined} " +
                         $"members=\"{string.Join(",", Members(leader.Group).Select(bot => bot.Name))}\"");
            }
        }
    }

    private static GameBot FindJoinableLeader(GameBot bot)
    {
        GameBot best = null;
        float bestDistance = float.MaxValue;
        foreach ((Group group, Squad squad) in Squads.ToArray())
        {
            if (squad.RegionId != bot.CurrentRegionID || squad.Realm != bot.Realm ||
                Members(group).Length >= GroupSize || squad.Leader == null || squad.Leader.Group != group)
                continue;
            float distance = squad.Leader.CurrentRegionID == bot.CurrentRegionID
                ? bot.GetDistanceTo(squad.Leader) : float.MaxValue;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = squad.Leader;
            }
        }
        return best;
    }

    private static Squad CreateSquad(ushort regionId, eRealm realm, GameBot leader, long musterStartedTick)
    {
        var group = new Group(leader);
        var squad = new Squad
        {
            Id = $"bg-{GlobalConstants.RealmToName(realm).ToLowerInvariant()}-{Interlocked.Increment(ref _nextSquadNumber):000}",
            RegionId = regionId,
            Realm = realm,
            Leader = leader,
            MusterStartedTick = musterStartedTick > 0 ? musterStartedTick : GameLoop.GameLoopTime,
        };
        // Registered before anyone joins: a member's coordinator pulse on another thread must never find an
        // unowned bot party and open a session for it.
        Squads[group] = squad;
        GroupMgr.AddGroup(group);
        if (!group.AddMember(leader))
        {
            Squads.TryRemove(group, out _);
            GroupMgr.RemoveGroup(group);
            return null;
        }
        return squad;
    }
}
