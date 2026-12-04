using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading;
using DOL.AI.Brain;
using DOL.Logging;

namespace DOL.GS;

/// <summary>
/// Owner 2026-10-27 / 2026-11-27: gamebots on a battleground tour form parties that roam the field or assault the central
/// keep together. A non-stealth bot enters alone, joins the nearest role-compatible party or opens a group of one;
/// a member waits at the portal keep until its leader fetches it. A party leaves when the frontier readiness is met
/// (members around the leader, RvR resources, buffs done, five-second settle); a newcomer or a released casualty
/// waits at the portal keep and the whole party fetches it. These parties are not coordinator sessions:
/// AutonomousBotGroupCoordinator.Pulse leaves them alone. They use the same formation and the same 600/300 group-travel
/// helper as the frontier parties. A member that leaves the battleground leaves the party first.
/// </summary>
public static class AutonomousBattlegroundSquads
{
    private static readonly Logger Log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

    public const int MinimumSize = 3;
    public const int MaximumSize = 8;
    public const int GroupSize = 8;
    public const int GatherRadius = 2_500;

    private const long PassMilliseconds = 10_000;

    private sealed class Squad
    {
        public required string Id { get; init; }
        public required ushort RegionId { get; init; }
        public required eRealm Realm { get; init; }
        public GameBot Leader;
        public bool Departed;
        public bool Fetching;
        // Owner 2026-11-27: the RvR-like regroup before the next step: formation, resources, buffs and a five-second settle.
        public long ReadySince;
        public long BuffHoldSince;
        public bool BuffHoldFinished;
        public bool HadCombat;
        public bool Regrouping;
    }

    private static readonly ConcurrentDictionary<Group, Squad> Squads = new();
    // Owner 2026-12-04: a member removed from a battleground party must reach its portal keep before it can
    // join another BG party. A BG death already releases at that portal keep; the mark clears on arrival.
    private static readonly ConcurrentDictionary<long, byte> ResetAtPortal = new();
    private static long _nextPassTick;
    private static int _running;
    private static int _nextSquadNumber;

    // Owner 2026-10-27: party members do not scatter, and regroup when they have. A member lets a target go once it
    // is further than this from the leader (unless it is fighting that member).
    public const int ChaseLeash = 1_800;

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

    // Owner 2026-11-27: where the leader stops at the portal keep to fetch a waiting member. It is well inside
    // AutonomousRvrPickup.PickupRadius, so the member leaves the keep and joins the formation as soon as the leader arrives.
    public const int PortalArrivalRadius = 400;

    /// <summary>The leader of the bot's battleground party, or null when it is not in one.</summary>
    public static GameBot LeaderOf(GameBot bot) =>
        bot?.Group != null && Squads.TryGetValue(bot.Group, out Squad squad) ? squad.Leader : null;

    private static long BotKey(GameBot bot) => bot.DatabaseID > 0 ? bot.DatabaseID : bot.ObjectID;

    /// <summary>Owner 2026-12-04: true while a bot removed from a BG party still owes its portal-keep reset.</summary>
    public static bool MustResetAtPortal(GameBot bot) =>
        bot != null && ResetAtPortal.ContainsKey(BotKey(bot));

    /// <summary>Owner 2026-12-04: clears the portal-keep reset mark, on arrival or on a BG release there.</summary>
    public static void ClearPortalReset(GameBot bot)
    {
        if (bot != null)
            ResetAtPortal.TryRemove(BotKey(bot), out _);
    }

    /// <summary>Owner 2026-12-04: the same arrival point the portal-keep muster uses.</summary>
    public static bool IsAtPortal(GameBot bot)
    {
        if (bot == null)
            return false;
        BattlegroundBrackets.Bracket bracket = BattlegroundBrackets.ForRegion(bot.CurrentRegionID);
        GameLocation arrival = bracket == null ? null : BattlegroundBrackets.BotArrival(bracket, bot.Realm);
        if (arrival == null)
            return false;
        float dx = bot.X - arrival.X;
        float dy = bot.Y - arrival.Y;
        return dx * dx + dy * dy <= PortalArrivalRadius * PortalArrivalRadius;
    }

    /// <summary>Owner 2026-12-04: a marked bot may join again only once it stands at its portal keep.</summary>
    public static bool MayForm(bool mustResetAtPortal, bool atPortal) => !mustResetAtPortal || atPortal;

    private static bool AllowedToForm(GameBot bot)
    {
        long key = BotKey(bot);
        if (!ResetAtPortal.ContainsKey(key))
            return true;
        if (!MayForm(true, IsAtPortal(bot)))
            return false;
        if (ResetAtPortal.TryRemove(key, out _))
            Log.Info($"BG_SQUAD_PORTAL_RESET bot=\"{bot.Name}\" id={key} region={bot.CurrentRegionID} at={bot.X},{bot.Y},{bot.Z}");
        return true;
    }

    public static bool IsMustering(GameBot bot) =>
        SquadOf(bot) is { Departed: false };

    public static bool HasDeparted(GameBot bot) =>
        SquadOf(bot) is { Departed: true };

    public static bool IsFetching(GameBot bot) =>
        SquadOf(bot) is { Fetching: true };

    public static bool AnyWaiting(Group group) =>
        group != null && Members(group).Any(member => member.WaitingAtFrontierKeep);

    /// <summary>Owner 2026-11-27: whether the party still has the RvR place the candidate fills. A full party
    /// and a party whose places are covered refuse the candidate.</summary>
    public static bool CanJoin(GameBot candidate, Group group)
    {
        if (candidate?.CharacterClass == null || candidate.Group != null || group == null)
            return false;
        GameBot[] members = Members(group);
        if (members.Length == 0 || members.Length >= GroupSize)
            return false;
        var current = members.Select(AutonomousRvrRoster.RolesOf).ToArray();
        return AutonomousRvrRoster.CanJoin(current, AutonomousRvrRoster.RolesOf(candidate), candidate.Realm);
    }

    /// <summary>Owner 2026-11-27: the party stands ready for its next step: the living members that are not
    /// waiting at a keep are around the leader (within the horizontal follow radius, with a vertical tolerance),
    /// nobody fights, the resources are RvR-ready and the buff pass is done. The five-second settle debounces the
    /// start. A member waiting at a keep does not count: the leader fetches it separately, after the regroup.</summary>
    public static bool ReadyToStep(GameBot leader, long now)
    {
        if (leader?.Group == null || LeaderOf(leader) != leader || SquadOf(leader) is not { } squad)
            return false;
        GameBot[] members = Members(leader.Group);
        GameBot[] ready = members
            .Where(member => member.IsAlive && !member.IsReturningAfterRelease &&
                !member.WaitingAtFrontierKeep && !member.IsOnStableMasterRoute &&
                member.CurrentRegionID == leader.CurrentRegionID)
            .ToArray();
        if (ready.Length == 0 || !ready.Contains(leader))
        {
            ResetReady(squad);
            return false;
        }
        if (AutonomousBotGroupCoordinator.AnyoneFighting(ready))
        {
            ResetReady(squad);
            return false;
        }
        bool together = ready.All(member =>
            AutonomousRendezvousAttendance.FollowsLeader(leader, member, true));
        bool resources = ready.All(member => AutonomousGroupRecoveryState.ResourcesReady(
            member.HealthPercent, member.ManaPercent, member.EndurancePercent, member.MaxMana > 0));
        if (!together || !resources)
        {
            ResetReady(squad);
            return false;
        }
        if (BuffHoldActive(squad, ready, now))
            return false;
        if (squad.ReadySince == 0)
            squad.ReadySince = now;
        return now - squad.ReadySince >= AutonomousGroupRecoveryState.ReadySettleMilliseconds;
    }

    /// <summary>Owner 2026-11-27: the party is regrouping after a fight or a fetch; the leader holds it around itself.</summary>
    public static bool IsRegrouping(GameBot bot) =>
        SquadOf(bot) is { } squad && (squad.HadCombat || squad.Regrouping);

    /// <summary>Owner 2026-11-28: the party is waiting around its leader (muster, fetch or regroup) or has a
    /// comrade at the keep. The members can run their buff pass while they stand.</summary>
    public static bool HoldsForBuffs(GameBot bot) =>
        SquadOf(bot) is { } squad &&
        (!squad.Departed || squad.Fetching || squad.HadCombat || squad.Regrouping || AnyWaiting(bot.Group));

    /// <summary>Owner 2026-11-27: records that the party fought, so the leader regroups around itself when the fight
    /// is over even if the combat turn never reached the world controller.</summary>
    public static void NoteCombat(Group group)
    {
        if (group != null && Squads.TryGetValue(group, out Squad squad))
        {
            squad.HadCombat = true;
            ResetReady(squad);
        }
    }

    /// <summary>Owner 2026-11-27: after a fight the leader holds the party around itself until
    /// <see cref="ReadyToStep"/> is true. The released at the keep do not hold it; the leader fetches them.</summary>
    public static bool TryHoldForRegroup(GameBot leader, long now)
    {
        if (leader?.Group == null || LeaderOf(leader) != leader || SquadOf(leader) is not { } squad)
            return false;
        GameBot[] members = Members(leader.Group);
        if (AutonomousBotGroupCoordinator.AnyoneFighting(members))
        {
            squad.HadCombat = true;
            ResetReady(squad);
            return false;
        }
        if (!squad.HadCombat && !squad.Regrouping)
            return false;
        if (ReadyToStep(leader, now))
        {
            squad.HadCombat = false;
            squad.Regrouping = false;
            ResetReady(squad);
            return false;
        }
        return true;
    }

    private static bool BuffHoldActive(Squad squad, GameBot[] ready, long now)
    {
        if (squad.BuffHoldFinished)
            return false;
        if (squad.BuffHoldSince == 0)
        {
            squad.BuffHoldSince = now;
            // Owner 2026-11-28: the battleground controller keeps its hold status ahead of the brain's maintenance
            // pass; ask every member for a scan now so the hold does not wait for the 300-second cap.
            foreach (GameBot member in ready)
                if (member.Brain is BotBrain brain)
                    brain.RequestBuffScan();
        }
        GameBot[] buffing = AutonomousBotGroupCoordinator.MembersStillBuffing(ready, now);
        bool fighting = AutonomousBotGroupCoordinator.AnyoneFighting(ready);
        if (!AutonomousBotGroupCoordinator.BuffHoldDone(now - squad.BuffHoldSince, fighting, buffing.Length))
        {
            squad.ReadySince = 0;
            return true;
        }
        squad.BuffHoldFinished = true;
        return false;
    }

    private static void ResetReady(Squad squad)
    {
        squad.ReadySince = 0;
        squad.BuffHoldSince = 0;
        squad.BuffHoldFinished = false;
    }

    public static bool NeedsFetch(GameBot leader) =>
        SquadOf(leader) is { Departed: true, Fetching: false } && AnyWaiting(leader.Group);

    /// <summary>Owner 2026-11-27: the tour ends only when its assignment expired or the level has no bracket left.
    /// A level-up that changes bracket, or a walk to the portal keep, is not the end of the battleground tour.</summary>
    public static bool EndsTour(bool activeAssignment, bool levelHasBracket) =>
        !activeAssignment || !levelHasBracket;

    /// <summary>Owner 2026-11-27: the solo rush back to an assault call skips rest; a party at the portal does not,
    /// because its departure and fetch wait for the RvR resources.</summary>
    public static bool SkipsPortalRestDuringAssault(bool assaultCalled, bool waitingForParty) =>
        assaultCalled && !waitingForParty;

    public static bool FetchReady(GameBot leader) =>
        IsFetching(leader) && !AnyWaiting(leader.Group);

    public static void Depart(GameBot leader)
    {
        if (SquadOf(leader) is not { Departed: false } squad)
            return;
        squad.Departed = true;
        squad.Fetching = false;
        ResetReady(squad);
        squad.HadCombat = false;
        squad.Regrouping = false;
        // A released comrade at the keep stays there: it does not hold the departure, and the leader fetches it next.
        foreach (GameBot member in WaitingMembers(leader.Group).Where(member => !member.BattlegroundWaitFromRelease))
            member.CompleteBattlegroundPickup("group-departure");
        Log.Info($"BG_SQUAD_DEPARTED squad={squad.Id} leader=\"{leader.Name}\" members={Members(leader.Group).Length}");
    }

    public static void BeginFetch(GameBot leader)
    {
        if (SquadOf(leader) is not { Departed: true, Fetching: false } squad)
            return;
        squad.Fetching = true;
        ResetReady(squad);
        Log.Info($"BG_SQUAD_FETCH squad={squad.Id} leader=\"{leader.Name}\" waiting={WaitingMembers(leader.Group).Length}");
    }

    public static void CompleteFetch(GameBot leader)
    {
        if (SquadOf(leader) is not { Fetching: true } squad)
            return;
        squad.Fetching = false;
        squad.Departed = true;
        ResetReady(squad);
        squad.HadCombat = false;
        squad.Regrouping = true;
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

    /// <summary>Owner 2026-11-27: a leader is not waiting for another leader. A newcomer wait ends when the bot
    /// takes the lead; a released leader keeps its wait until it is back at the portal keep and rested.</summary>
    private static void ClearLeaderWait(GameBot leader)
    {
        if (leader != null && leader.WaitingAtFrontierKeep && !leader.BattlegroundWaitFromRelease)
            leader.CompleteBattlegroundPickup("leader");
    }

    /// <summary>
    /// Splits bots (by position) into parties: each one takes the nearest others within <paramref name="radius"/>, up
    /// to <paramref name="maximum"/>, and forms only with at least <paramref name="minimum"/>. Used by the pure squad
    /// test; the live battleground parties use <see cref="Form"/>.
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

    /// <summary>Diagnostic only (owner 2026-12-04): which CanServe condition fails, in the same
    /// order as CanServe, so BG_SQUAD_MEMBER_LEFT says whether the removal was real or transient.</summary>
    private static string WhyCannotServe(GameBot bot, ushort regionId, DateTime utcNow)
    {
        if (bot == null) return "null";
        if (!bot.IsAutonomousWorldBot) return "not-autonomous";
        if (bot.IsTemporaryGroupHelper) return "temporary-helper";
        if (bot.IsPlayerLedGroup) return "player-led";
        if (bot.ObjectState != GameObject.eObjectState.Active) return $"inactive({bot.ObjectState})";
        if (bot.CharacterClass == null) return "no-class";
        if (AutonomousRvrFormation.IsSoloStealth((eCharacterClass)bot.CharacterClass.ID)) return "solo-stealth";
        if (bot.CurrentRegionID != regionId) return $"region={bot.CurrentRegionID},squad={regionId}";
        BattlegroundBrackets.Bracket bracket = BattlegroundBrackets.ForRegion(regionId);
        if (bracket == null) return $"no-bracket({regionId})";
        if (!BattlegroundBrackets.Allows(bracket, bot.Level))
            return $"level={bot.Level},bracket={bracket.MinLevel}-{bracket.MaxLevel}";
        if (!AutonomousObjectiveAssignments.Is(bot, eAutonomousObjectiveKind.Battleground)) return "objective";
        if (!AutonomousObjectiveAssignments.HasActivePveAssignment(bot.PersistentRecord, utcNow)) return "assignment";
        return "ok";
    }

    /// <summary>Owner 2026-11-28: member-first. During an assault call, if the squad leader is not near the
    /// enemy central keep but another member is, that member leads the squad there and the group follows it.</summary>
    public static bool ShouldPromoteAssaultLeader(bool callActive, bool enemyKeep, bool leaderAssigned, bool memberAssigned) =>
        callActive && enemyKeep && !leaderAssigned && memberAssigned;

    private static void PromoteAssaultLeaders()
    {
        foreach ((Group group, Squad squad) in Squads.ToArray())
        {
            if (squad.Leader == null || squad.Leader.Group != group) continue;
            bool callActive = AutonomousBattlegroundWave.IsCalled(squad.RegionId, squad.Realm);
            if (!callActive) continue;
            var central = GameServer.KeepManager?.GetKeepsOfRegion(squad.RegionId)
                .FirstOrDefault(keep => !keep.IsPortalKeep);
            if (central == null) continue;
            Point3D keepPoint = new(central.X, central.Y, central.Z);
            GameBot leader = squad.Leader;
            bool leaderAssigned = leader.IsAlive && leader.CurrentRegionID == squad.RegionId &&
                !leader.WaitingAtFrontierKeep && !leader.IsReturningAfterRelease &&
                leader.IsWithinRadius(keepPoint, AutonomousBattlegroundWave.ParticipantRadius);
            GameBot assigned = Members(group)
                .Where(member => member != leader && member.IsAlive && member.CurrentRegionID == squad.RegionId &&
                    !member.WaitingAtFrontierKeep && !member.IsReturningAfterRelease &&
                    member.IsWithinRadius(keepPoint, AutonomousBattlegroundWave.ParticipantRadius))
                .OrderBy(member => member.GetDistanceTo(keepPoint))
                .FirstOrDefault();
            if (!ShouldPromoteAssaultLeader(callActive, central.Realm != squad.Realm, leaderAssigned, assigned != null))
                continue;
            SetLeader(group, squad, assigned);
            Log.Info($"BG_SQUAD_ASSAULT_LEADER squad={squad.Id} from=\"{leader.Name}\" to=\"{assigned.Name}\" " +
                     $"keep=\"{central.Name}\" region={squad.RegionId} at={assigned.X},{assigned.Y},{assigned.Z}");
        }
    }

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
            PromoteAssaultLeaders();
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
            foreach (GameBot member in Members(group))
            {
                if (CanServe(member, squad.RegionId, utcNow))
                    continue;
                string why = WhyCannotServe(member, squad.RegionId, utcNow);
                if (why == "ok") why = "transient";
                // Owner 2026-12-04: the tour expiring is a renewal, not a removal, unless a service is due or
                // the bot must yield its slot. Removing it here made it leave and rejoin on the same pass.
                if (why == "assignment" &&
                    AutonomousObjectiveAssignments.ShouldRenewBattlegroundInPlace(
                        AutonomousObjectiveAssignments.IsBetweenPveTasks(member),
                        AutonomousObjectiveAssignments.NeedsPriorityService(member),
                        AutonomousObjectiveAssignments.ShouldYieldBattlegroundSlot(member)) &&
                    AutonomousObjectiveAssignments.RenewBattlegroundTenure(member))
                {
                    Log.Info($"BG_SQUAD_MEMBER_RENEWED squad={squad.Id} bot=\"{member.Name}\" level={member.Level} " +
                             $"expires={member.PersistentRecord.ObjectiveExpiresUtc}");
                    continue;
                }
                bool endTour = member.IsAutonomousWorldBot && !member.IsTemporaryGroupHelper && !member.IsPlayerLedGroup &&
                    member.ObjectState == GameObject.eObjectState.Active && member.CharacterClass != null &&
                    !AutonomousRvrFormation.IsSoloStealth((eCharacterClass)member.CharacterClass.ID) &&
                    AutonomousObjectiveAssignments.Is(member, eAutonomousObjectiveKind.Battleground) &&
                    EndsTour(AutonomousObjectiveAssignments.HasActivePveAssignment(member.PersistentRecord, utcNow),
                        BattlegroundBrackets.LevelHasBracket(member.Level));
                RemoveMember(group, squad, member, $"no longer serves: {why}");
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
            else if (!squad.Leader.IsAlive ||
                     squad.Leader.WaitingAtFrontierKeep && squad.Leader.BattlegroundWaitFromRelease)
            {
                // Owner 2026-11-27: a leader released at the keep does not hold the restart; a living comrade
                // takes over, as in the frontier, and the released leader is fetched afterwards.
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
        // Owner 2026-12-04: a removed member must reset at its portal keep before joining another BG party.
        ResetAtPortal[BotKey(member)] = 1;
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
        ResetReady(squad);
        if (wasLeader)
            SetLeader(group, squad, ChooseLeader(remaining.Where(other => other.IsAlive)) ?? remaining.FirstOrDefault());
    }

    private static void SetLeader(Group group, Squad squad, GameBot leader)
    {
        if (leader == null)
            return;
        ClearLeaderWait(leader);
        if (leader == squad.Leader && group.LivingLeader == leader)
            return;
        squad.Leader = leader;
        group.MakeLeader(leader);
        ResetReady(squad);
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
                          !bot.IsReturningAfterRelease && !bot.BattlegroundWaitFromRelease &&
                          BattlegroundBrackets.IsBattlegroundRegion(bot.CurrentRegionID) &&
                          !AutonomousRealmRaid.IsReserved(bot) && CanServe(bot, bot.CurrentRegionID, utcNow) &&
                          AllowedToForm(bot))
            .GroupBy(bot => (bot.CurrentRegionID, bot.Realm))
            .ToArray();
        foreach (var side in candidates)
        {
            List<GameBot> free = side.OrderBy(_ => Random.Shared.Next()).ToList();
            // Active parties first: a newcomer joins the nearest one with an RvR place for its role, including a
            // party of one already set out. It waits at the portal keep until its leader comes back for it.
            foreach (GameBot bot in free.ToArray())
            {
                GameBot leader = FindJoinableLeader(bot);
                if (leader == null)
                    continue;
                if (leader.Group.AddMember(bot))
                {
                    if (SquadOf(leader) is { } joinedSquad)
                        ResetReady(joinedSquad);
                    // Owner 2026-12-04: a member removed and re-added in the same pass is already
                    // on the field beside its leader; only a genuine far newcomer waits at the keep.
                    if (!bot.IsWithinRadius(leader, 2000))
                        MarkWaiting(bot, "Waiting at the portal keep for its party");
                    Log.Info($"BG_SQUAD_JOINED squad={SquadOf(leader)?.Id} bot=\"{bot.Name}\" leader=\"{leader.Name}\"");
                    free.Remove(bot);
                }
            }
            // No active party with room: a free newcomer opens its own group of one. The next formation pass lets
            // the other free bots join it by role; a full or role-complete party refuses them.
            GameBot solo = free.FirstOrDefault();
            if (solo != null)
            {
                Squad squad = CreateSquad(side.Key.CurrentRegionID, side.Key.Realm, solo);
                if (squad != null)
                {
                    free.Remove(solo);
                    Log.Info($"BG_SQUAD_FORMED squad={squad.Id} battleground={BattlegroundBrackets.ForRegion(side.Key.CurrentRegionID)?.Name} " +
                             $"realm={GlobalConstants.RealmToName(side.Key.Realm)} size=1 members=\"{solo.Name}\"");
                }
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
                Members(group).Length >= GroupSize || squad.Leader == null || squad.Leader.Group != group ||
                !squad.Leader.IsAlive || squad.Leader.CurrentRegionID != bot.CurrentRegionID)
                continue;
            if (!CanJoin(bot, group))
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

    private static Squad CreateSquad(ushort regionId, eRealm realm, GameBot leader)
    {
        var group = new Group(leader);
        var squad = new Squad
        {
            Id = $"bg-{GlobalConstants.RealmToName(realm).ToLowerInvariant()}-{Interlocked.Increment(ref _nextSquadNumber):000}",
            RegionId = regionId,
            Realm = realm,
            Leader = leader,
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
        ClearLeaderWait(leader);
        return squad;
    }
}
