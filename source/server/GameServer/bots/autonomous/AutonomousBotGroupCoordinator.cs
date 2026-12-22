using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using DOL.Logging;
using DOL.AI.Brain;
using DOL.Database;
using OfflineDaoc.Configuration;

namespace DOL.GS;

/// <summary>
/// Low-frequency coordination for persistent bot-created parties.  Combat and
/// movement still use the normal world actors; this class only gives those
/// actors one rendezvous, one camp and one difficulty history.
/// </summary>
public static partial class AutonomousBotGroupCoordinator
{
    private static readonly Logger Log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
    private static readonly LogRateLimiter DiagnosticLog = new();
    // Owner 2026-11-22: handled fallbacks log once per group and window, not once per occurrence.
    private const long GroupDiagnosticWindowMilliseconds = 10 * 60_000;
    public const string MetadataPrefix = "offline-group-v1:";
    // Members must actually reach their own slot. The former 135-unit test
    // declared a pile at the rendezvous center "assembled" even though every
    // intended formation point was still inside that broad radius.
    private const int CohesionRadius = 500;

    /// <summary>Set on the leader's TempProperties by its controller once it stands at the border keep it was sent to (read here).</summary>
    public const string DisbandArrivedKey = "RvrDisbandArrived";

    /// <summary>How near its leader a member must be, at the keep, for the group to dissolve.</summary>
    public const int DisbandGatherRadius = 700;
    private const int MaximumPveRecruitmentDistance = 30_000;

    /// <summary>Owner 2026-11-18: a PvE bot that waits for a group in vain reaches farther as it waits; after this long there is no limit.</summary>
    public const long PveRecruitmentUnlimitedAfterMilliseconds = 10 * 60_000L;

    /// <summary>How much farther a waiting PvE bot may recruit for each minute it has waited.</summary>
    public const int PveRecruitmentGrowthPerMinute = 30_000;
    // A verified broken route gets one bounded retry. Initial attendance then
    // sheds that no-show; an active locked party ends its task instead of
    // holding every survivor in a permanent regroup.
    public const long UnreachableRouteRetryMilliseconds = 60_000;
    public const long UnreachableRouteGraceMilliseconds = 2 * 60_000L;
    public const long LeaderStagingTimeoutMilliseconds = 20 * 60_000L;

    /// <summary>
    /// Owner 2026-11-02: "ok ma deve essere espulso dal gruppo". A member that cannot reach the rendezvous gets
    /// UnreachableRouteGraceMilliseconds of retries; past that it is removed from the party (never the leader, which is
    /// the anchor the rest read). Leaving it out of the count only left it trailing the warband for ever.
    /// </summary>
    public static bool ExpelsUnreachableMember(eAutonomousObjectiveKind objective, bool isLeader, long waitedMilliseconds) =>
        objective == eAutonomousObjectiveKind.RvR && !isLeader && waitedMilliseconds >= UnreachableRouteGraceMilliseconds;

    private static readonly object Sync = new();
    private static readonly Dictionary<Group, Session> Sessions = new();
    // Callers hold Sync; the membership property is evaluated just once here.
    private static bool TryGetSession(Group group, out Session session)
    {
        session = null;
        return group != null && Sessions.TryGetValue(group, out session);
    }
    private static long _nextGroupPveFormationTick;
    private static long _nextRvrFormationTick;
    // When each RvR bot started to wait for a group (bot id -> tick); a group of seven may start after forty-five minutes of it.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, long> RvrWaitingSince = new();
    private static long _lastMaintenanceTick = long.MinValue;
    private static long _maintenanceRetryTick;
    private static int _nextGroupNumber;
    private static readonly string RuntimeGroupToken = Guid.NewGuid().ToString("N")[..6];

    // eRealm.Albion and eRealm._FirstPlayerRealm share the value 1, so ToString()
    // named Albion groups "_firstplayerrealm-..." in the launcher and the logs.
    public static string SessionId(eRealm realm, int number) =>
        $"{GlobalConstants.RealmToName(realm).ToLowerInvariant()}-{RuntimeGroupToken}-{number:000}";

    public sealed record SharedCamp(string Id, string MonsterName, string ZoneName, ushort RegionId, int X, int Y, int Z, bool IsDungeon, bool IsFrontier, int TargetLevel = 0);
    public sealed record Directive(string GroupId, string Phase, string SharedGoal, string Status, eAutonomousObjectiveKind ObjectiveKind, GameBot Leader,
        Vector3 Rendezvous, SharedCamp Camp, int BotMemberCount, int AverageLevel, int WipePenalty,
        int PreferredLevelBonus, bool IsDynamic)
    {
        public ushort RendezvousRegion { get; init; }
        public string LeaderName { get; init; } = string.Empty;
        public string RendezvousName { get; init; } = string.Empty;
        public bool AvoidsFrontierCamps { get; init; }
        public GameBot Puller { get; init; }
        public bool LeaderReadyForAssembly { get; init; }
        /// <summary>Owner 2026-11-14: the group's time is up and its destination is the nearest border keep, where it dissolves.</summary>
        public bool Disbanding { get; init; }
        public bool GroupCombatActive { get; init; }
        public bool RecoveringBetweenPulls { get; init; }
    }

    public sealed class StoredMetadata
    {
        public string GroupId { get; set; } = string.Empty;
        public string Phase { get; set; } = string.Empty;
        public string SharedGoal { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public bool HasTaskClock { get; set; }
        public bool TaskTimerPaused { get; set; }
        public long TaskRemainingMilliseconds { get; set; }
        public string TaskExpiresUtc { get; set; } = string.Empty;
        public string MeetUpDeadlineUtc { get; set; } = string.Empty;
        public string LeaderName { get; set; } = string.Empty;
        public string RendezvousName { get; set; } = string.Empty;
        public string PullerName { get; set; } = string.Empty;
        public string MemberRole { get; set; } = string.Empty;
    }

    private sealed class Session
    {
        public required Group Group { get; init; }
        // Keep one authoritative leader while the actor is alive and still in
        // this party. Group.LivingLeader can change transiently while persistent
        // bots cross a region boundary one at a time; following that transient
        // value split dungeon parties and could deadlock them on opposite sides
        // of an aggressive corridor blocker.
        public required GameBot Leader { get; set; }
        public required string Id { get; init; }
        public required Vector3 Rendezvous { get; set; }
        public required AutonomousGroupTaskClock TaskClock { get; init; }
        public string Phase { get; set; } = "Leader staging";
        // Meetup overhaul (2026-10-06): the leader plans the camp while the party forms; the party
        // meets at the safe town nearest that camp, every member travelling at once.
        public bool MeetupPlanned { get; set; }
        public SharedCamp PlannedCamp { get; set; }
        public string RendezvousName { get; set; } = string.Empty;
        public bool LeaderReadyForAssembly { get; set; }
        /// <summary>The task time is up: the group goes to the nearest border keep and dissolves there (UpdateDisbanding).</summary>
        public bool Disbanding { get; set; }
        public bool CombatObserved { get; set; }
        public string RaidMusterEvent { get; set; }
        public bool RecoveringBetweenPulls { get; set; }
        public ushort DungeonArrivalRegion { get; set; }
        public Vector3 DungeonInteriorStagingPoint { get; set; }
        public int DungeonExteriorEdge { get; set; }
        public ushort DungeonExteriorRegion { get; set; }
        public Dictionary<long, Vector3> DungeonExteriorSlots { get; } = new();
        public long DungeonArrivalHoldUntilTick { get; set; }
        /// <summary>When the party, all at its muster, began waiting for the buffs to finish; 0 when it is not waiting.</summary>
        public long BuffHoldSince
        {
            get => _buffHoldSince;
            set
            {
                _buffHoldSince = value;
                if (value == 0) BuffHoldFinished = false;
            }
        }
        private long _buffHoldSince;
        /// <summary>The wait has ended (settled, fighting or cap) and was logged: it is not evaluated or logged again until the party leaves its muster.</summary>
        public bool BuffHoldFinished { get; set; }
        /// <summary>Owner 2026-11-17: when a wait for the buffs on the road ended at its cap; the next one is not held before the rearm time.</summary>
        public long TravelBuffHoldCapTick { get; set; }
        public string DungeonArrivalCompletedCampId { get; set; } = string.Empty;
        public SharedCamp Camp { get; set; }
        // When the current camp was chosen, and whether the party's arrival there was logged (AUTONOMOUS_GROUP_ARRIVED).
        public long CampAssignedTick { get; set; }
        public string ArrivalLoggedCampId { get; set; } = string.Empty;
        public Dictionary<string, long> RejectedDungeonCamps { get; } = new(StringComparer.Ordinal);
        public int WipePenalty { get; set; }
        /// <summary>The RvR regroup is at a border keep (a finished event, or the leader fell and released); once per regroup.</summary>
        public bool RegroupAtKeep { get; set; }
        /// <summary>Owner 2026-11-26: a finished RvR event sends the whole party back to the border keep of its region before a new objective.</summary>
        public bool ReturnToBorderKeep { get; set; }
        /// <summary>Diagnostics: the RvR party is in a fight that RVR_PARTY_FIGHT has announced, and since when.</summary>
        public long FightSinceTick { get; set; }
        public long? NoCampSinceTick { get; set; }
        public AutonomousGroupRecoveryState Recovery { get; } = new();
        public bool RecoveryRendezvousChosen { get; set; }
        public long NextRecoveryReadinessTick { get; set; }
        public int LockedSize { get; set; }
        public ushort RendezvousRegion { get; set; }
        // Owner 2026-11-01: "se il gruppo si separa devono raggrupparsi all'ultimo punto di raduno utilizzato." Snapshot
        // taken whenever an assembly completes, so a casualty later takes the party back to the last place it actually
        // met - not to the border keep it started from and not to wherever the survivor happens to stand.
        public AutonomousRendezvousAttendance Attendance { get; init; } = new();
        public Dictionary<long, Vector3> RendezvousSlots { get; } = new();
        public HashSet<long> HeldUnreachableMembers { get; } = new();
        public Dictionary<long, long> UnreachableSince { get; } = new();
        public HashSet<long> UnreachableRetried { get; } = new();
        public Dictionary<long, long> ExpeditionRouteRetry { get; } = new();
        public Dictionary<long, int> ExpeditionRouteFailures { get; } = new();
        /// <summary>
        /// Owner 2026-11-02: "i membri che hanno problemi del tipo 'non trovo la strada' vengono teletrasportati al punto
        /// di raduno". One teleport each, per rendezvous - not one per party: the first arrangement let only the first
        /// stranded member through, and albion-4b989f-030's leader was left holding at the Emain pad (20:54:41) while its
        /// neighbour had already been moved, so the party ended up split between Emain and Albion.
        /// </summary>
        public HashSet<long> TeleportedToRendezvous { get; } = new();
        public long NextAttendanceTick { get; set; }
        public long LeaderStagingDeadlineTick { get; set; }
        public DateTime LeaderStagingDeadlineUtc { get; set; }
        public bool ProcessingAttendanceRemovals { get; set; }
        public int PreferredLevelBonus { get; set; }
        public Dictionary<long, BotPveGroupRole> PveRoles { get; } = new();
        /// <summary>Roles of raid members released from this party, filled first by replacements.</summary>
        public List<BotPveGroupRole> ReleasedRaidRoles { get; } = new();
        public GameBot Puller { get; set; }
        public bool Ending { get; set; }
        public long SharedWatchdogProgressTick { get; set; }
        public long SharedWatchdogSampleTick { get; set; }
        public long SharedWatchdogExperience { get; set; }
        public Vector3 SharedWatchdogPosition { get; set; }
        public ushort SharedWatchdogRegion { get; set; }
        public Dictionary<long, (int Deaths, long SinceTick)> CorpseCombatClearSince { get; } = new();
        /// <summary>The camp of the wipe that is being waited out was already set aside (once per wipe).</summary>
        public bool WipeRecorded { get; set; }
        /// <summary>This PvE group was wiped out at (or on the way to) an outdoor frontier camp: its next camps lie outside the frontier.</summary>
        public bool AvoidsFrontierCamps { get; set; }
        /// <summary>The members that died (or released and are on their way back) in the casualty episode being waited out.</summary>
        public HashSet<long> WipeEpisode { get; } = new();
        public string PhaseBeforeCasualty { get; set; } = string.Empty;
        public eAutonomousObjectiveKind ObjectiveKind { get; init; }
        public Directive PublishedDirective;
        public GameBot[] PublishedMembers = [];
        public long PublishedAttendanceRevision = -1;
        public long? PublishedDeadlineTick;
        public long PublishedRemaining;
    }

    /// <summary>Population-wide work belongs to one service phase, not every
    /// member of every group. Own-party validity is still checked on each pulse.</summary>
    public static void PrepareCoordinatorTick()
    {
        long now = GameLoop.GameLoopTime;
        if (Interlocked.Read(ref _lastMaintenanceTick) == now || now < Interlocked.Read(ref _maintenanceRetryTick)) return;
        try
        {
            long lap = SlowSerialWork.Start();
            RealmEventNotices.Pulse(now);
            AutonomousRelicChat.Pulse(now);
            KeepCaptureChat.Pulse(now);
            DragonRaidChat.Pulse(now);
            RealmEventControls.Pulse();
            lap = SlowSerialWork.Lap("event notices and chat", lap);
            AutonomousRealmRaid.Pulse(now);
            AutonomousRealmRaid.RecruitForcedParty(now);
            lap = SlowSerialWork.Lap("realm raid", lap);
            AutonomousRvrEventLayer.PulseDefense(now);
            lap = SlowSerialWork.Lap("RvR defense", lap);
            RealmWarbandSupport.Pulse(now);
            lap = SlowSerialWork.Lap("warband support", lap);
            // Owner 2026-12-07: raid ends queued by the siege layer release their groups here, outside both locks.
            RaidLifecycle.Pulse();
            RelicRaid.Pulse(now);
            // Owner 2026-12-11 (dragon raid C5): the dragon raid's phases and end, on the same serial tick.
            DragonRaid.Pulse(now);
            // Owner 2026-12-08: the army muster placeholders missing after start are placed once, here (serial tick).
            ArmyMusterPoints.Pulse();
            // Owner 2026-12-08: once after start, relic keeps whose gate 1 and door 10 or 11 were loaded open open every door.
            Keeps.RelicKeepDoors.CheckAllOnce();
            AutonomousRvrEventLayer.PulseRelicChases(now);
            lap = SlowSerialWork.Lap("relic and dragon raids", lap);
            AutonomousObjectiveAssignments.ReconcileIfDue();
            lap = SlowSerialWork.Lap("objective assignments", lap);
            // Outside Sync: its group changes call back into OnMemberRemoved, which takes Sync.
            AutonomousBattlegroundSquads.Pulse(now);
            lap = SlowSerialWork.Lap("battleground squads", lap);
            lock (Sync)
            {
                if (_lastMaintenanceTick == now) return;
                Interlocked.Exchange(ref _lastMaintenanceTick, now);
                // The population-wide sweep ran every game-loop tick (~30/s) and rebuilt every
                // party's member array each time: the largest allocator on the server (117 MB in
                // 40 s, run 8 trace). Each party still checks itself on its own pulse.
                if (now >= _nextBrokenSessionSweep)
                {
                    _nextBrokenSessionSweep = now + BrokenSessionSweepMilliseconds;
                    RemoveBrokenSessions();
                }
                lap = SlowSerialWork.Lap("broken group sweep", lap);
                TryFormGroups();
                SlowSerialWork.Lap("group formation", lap);
            }
        }
        catch (Exception exception)
        {
            // A bad party/route used to fail one brain turn, not the server.
            // Keep that isolation after moving housekeeping to the phase owner.
            Interlocked.Exchange(ref _maintenanceRetryTick, now + 5_000);
            Log.Error("Population group maintenance failed; per-party combat remains active and maintenance will retry.", exception);
        }
    }

    public static string RvrForceId(GameBot bot)
    {
        lock (Sync)
        {
            return bot.Group != null && TryGetSession(bot.Group, out Session session) &&
                session.ObjectiveKind == eAutonomousObjectiveKind.RvR ? session.Id : $"rvr-{bot.DatabaseID}";
        }
    }

    /// <summary>
    /// Owner 2026-11-01: the leader of a party by its id. An RvR party's id is also its force id (see RvrForceId), which
    /// is what the RvR layer hands out, so the faction-chat announcement can speak as the group's leader.
    /// </summary>
    public static GameBot LeaderOfGroup(string groupId)
    {
        if (string.IsNullOrEmpty(groupId))
            return null;
        lock (Sync)
        {
            foreach (Session session in Sessions.Values)
                if (string.Equals(session.Id, groupId, StringComparison.Ordinal))
                    return session.Leader;
        }
        return null;
    }

    /// <summary>
    /// Read-only member count for the faction-chat representative. The announcer prefers the largest force when
    /// several parties follow the same objective; zero means no session by that id.
    /// </summary>
    public static int GroupSizeOf(string groupId)
    {
        if (string.IsNullOrEmpty(groupId))
            return 0;
        lock (Sync)
        {
            foreach (Session session in Sessions.Values)
                if (string.Equals(session.Id, groupId, StringComparison.Ordinal))
                    return BotMembers(session.Group).Length;
        }
        return 0;
    }

    /// <summary>Owner 2026-11-17 (/checkbot): the plan of a party in one line, read only; null when no session runs it.</summary>
    public static string DescribeSession(Group group)
    {
        lock (Sync)
        {
            if (!TryGetSession(group, out Session session)) return null;
            long remaining = session.TaskClock.DeadlineTick is long deadline
                ? Math.Max(0, deadline - GameLoop.GameLoopTime)
                : session.TaskClock.PausedRemainingMilliseconds;
            string clock = session.TaskClock.HasStarted ? $"{remaining / 60_000} min left{(session.TaskClock.IsPaused ? " (paused)" : string.Empty)}" : "not started";
            return $"{session.Id}  |  phase {session.Phase}  |  leader {session.Leader?.Name}  |  meeting point {session.RendezvousName}  |  " +
                   $"camp {session.PlannedCamp?.MonsterName ?? "-"} ({session.PlannedCamp?.ZoneName ?? "-"})  |  task {clock}  |  " +
                   $"disbanding {session.Disbanding}  |  fight seen {session.CombatObserved}  |  recovering between pulls {session.RecoveringBetweenPulls}";
        }
    }

    public static Directive Pulse(GameBot bot)
    {
        if (bot?.IsAutonomousWorldBot != true || bot.IsTemporaryGroupHelper)
            return null;

        PrepareCoordinatorTick();
        lock (Sync)
        {
            if (bot.Group != null && TryGetSession(bot.Group, out Session currentSession))
                RemoveBrokenSession(currentSession.Group, currentSession);
            if (bot.Group == null)
            {
                ClearMetadata(bot, false);
            }

            Group group = bot.Group;
            if (group == null)
                return null;
            // A battleground party is run by AutonomousBattlegroundSquads, never by a session.
            if (AutonomousBattlegroundSquads.Owns(group))
                return null;

            GameBot[] members = BotMembers(group);
            if (members.Length == 0)
                return null;

            // Objective membership is authoritative.  A rebalance can never
            // leave a mixed PvE/RvR party running under the leader's old task.
            if (!group.GetMembersInTheGroup().Any(member => member is GamePlayer))
            {
                eAutonomousObjectiveKind purpose = AutonomousObjectiveAssignments.KindFor(members[0]);
                if (members.Any(member => AutonomousObjectiveAssignments.KindFor(member) != purpose))
                {
                    group.DisbandGroup();
                    return null;
                }
            }

            // Player-led parties are visible in the launcher, but the human is
            // deliberately not serialized or included in the bot count.
            if (group.GetMembersInTheGroup().Any(member => member is GamePlayer))
            {
                string key = $"player-{RuntimeHelpers.GetHashCode(group):x8}";
                string goal = "Assist the player-led party";
                string status = members.Any(member => member.InCombat) ? "Fighting with player" : "Following player formation";
                foreach (GameBot member in members)
                    SetMetadata(member, key, "Player-led", goal, status);
                return new(key, "Player-led", goal, status, eAutonomousObjectiveKind.SoloPve, members[0], new(bot.X, bot.Y, bot.Z), null,
                    members.Length, (int)Math.Round(members.Average(member => member.Level)), 0, 0, false);
            }

            if (!TryGetSession(group, out Session session))
            {
                GameBot leader = members.FirstOrDefault(member => member == group.LivingLeader) ?? members[0];
                session = NewSession(group, leader, objectiveKind: AutonomousObjectiveAssignments.KindFor(leader));
                if (session == null)
                {
                    group.DisbandGroup();
                    foreach (GameBot member in members)
                        AutonomousObjectiveAssignments.BeginSoloAfterGroupTask(member, "No connected rendezvous is available");
                    return null;
                }
                Sessions[group] = session;
            }

            // Owner 2026-11-09: an RvR group never has fewer than seven members; below that it is dissolved and its members go back to
            // wait for a new group. (A siege party formed in the field keeps its own, smaller minimum.)
            if (session.ObjectiveKind == eAutonomousObjectiveKind.RvR && AutonomousRvrFormation.BelowMinimum(members.Length) &&
                session.Camp?.Id.StartsWith("siege-party:", StringComparison.Ordinal) != true &&
                // Owner 2026-12-07: a raid takes whole groups of four or more; the raid, not the RvR minimum, decides when they leave.
                !RaidRoster.IsReserved(group))
            {
                DissolveSmallRvrGroup(session, members);
                return null;
            }

            if (!UpdateSession(session, members))
                return null;
            members = BotMembers(session.Group);
            if (bot.Group != session.Group || members.Length == 0)
                return null;
            return BuildDirective(session, members);
        }
    }

    /// <summary>
    /// Owner 2026-10-31: the RvR bots no longer keep a reserve of independent roamers (it was 35% of the realm's RvR cohort and
    /// the group size was rolled from one to eight); they form groups of eight (AutonomousRvrFormation).
    /// </summary>
    public static int MaximumGroupedForObjective(eAutonomousObjectiveKind objectiveKind, int rosterCount) =>
        Math.Max(0, rosterCount);   // owner 2026-10-31: no reserve of RvR solo roamers any more; the stealth classes stay alone by their own rule

    public static int MinimumSoloRvrReserve(int rosterCount) => rosterCount < 4
        ? Math.Max(0, rosterCount - 2)
        : Math.Max(2, (int)Math.Ceiling(rosterCount * 0.35d));

    public static int AvailableGroupSlotsForObjective(eAutonomousObjectiveKind objectiveKind, int realmRosterCount, int realmGroupedCount) =>
        Math.Max(0, MaximumGroupedForObjective(objectiveKind, realmRosterCount) - realmGroupedCount);

    public static bool ShouldContinueFormationSearch(eAutonomousObjectiveKind objectiveKind, int candidateRealmSlots) =>
        objectiveKind == eAutonomousObjectiveKind.RvR || candidateRealmSlots >= 2;

    public static void PublishCamp(GameBot bot, SharedCamp camp)
    {
        if (bot?.Group == null || camp == null)
            return;
        lock (Sync)
        {
            if (!TryGetSession(bot.Group, out Session session) ||
                IsAssemblyPhase(session.Phase) || session.Recovery.IsRegrouping)
                return;
            GameBot[] members = BotMembers(bot.Group);
            GameBot leader = ChooseLeader(session, members);
            if (leader != bot)
                return;
            AssignCamp(session, camp, members);
            WriteSessionMetadata(session, members);
        }
    }

    private static void AssignCamp(Session session, SharedCamp camp, GameBot[] members)
    {
        if (!string.Equals(session.Camp?.Id, camp?.Id, StringComparison.Ordinal))
            session.CampAssignedTick = GameLoop.GameLoopTime;
        if (session.ObjectiveKind == eAutonomousObjectiveKind.GroupPve)
        {
            if (!string.IsNullOrEmpty(session.Camp?.Id) &&
                !string.Equals(session.Camp.Id, camp?.Id, StringComparison.Ordinal))
                AutonomousCampCompetition.ReleasePve(session.Camp.Id, session.Id);
            if (!string.IsNullOrEmpty(camp?.Id))
                AutonomousCampCompetition.TryReservePve(camp.Id, session.Id, Math.Max(1, members.Length), GameLoop.GameLoopTime);
        }
        session.Camp = camp;
        session.DungeonArrivalRegion = 0;
        session.DungeonInteriorStagingPoint = default;
        session.DungeonArrivalHoldUntilTick = 0;
        session.DungeonArrivalCompletedCampId = string.Empty;
        session.NoCampSinceTick = null;
        if (session.Phase == "Meeting up")
            BotEmotes.SetOut(session.Leader);
        session.Phase = "Traveling";
        StartTaskClock(session, members);
    }

    /// <summary>
    /// Called once by the leader of a forming PvE party with the camp it would choose (null when none).
    /// The rendezvous moves to the safe town nearest that camp when one is closer than the original
    /// town, every member has a formation slot there and one of them can walk to it, and every member travels at once (no leader-first staging).
    /// Run 8: followers waited in place for the leader, then the assembled party travelled a median
    /// 102k units to its first camp, two thirds of them in another region.
    /// </summary>
    /// <remarks>Owner 2026-12-17: a 100 ms zone-step budget with 1 s retries was tried (0.3.16) and removed:
    /// the members travel between retries and every town point is a random navmesh sample, so the cached
    /// corridor answers never matched and the slices made no progress; after five slices the whole search
    /// ran anyway. The distance check before the member proofs stayed.</remarks>
    public static bool PlanMeetupNearCamp(GameBot leader, SharedCamp camp)
    {
        if (leader?.Group == null) return false;
        lock (Sync)
        {
            if (!TryGetSession(leader.Group, out Session session) || session.MeetupPlanned ||
                session.ObjectiveKind != eAutonomousObjectiveKind.GroupPve || session.Phase != "Leader staging" ||
                AutonomousRealmRaid.GetView(session.Group) != null)
                return false;
            GameBot[] members = BotMembers(leader.Group);
            if (members.Length < 2 || ChooseLeader(session, members) != leader) return false;
            Region campRegion = camp != null ? WorldMgr.GetRegion(camp.RegionId) : null;
            Vector3 campPoint = camp != null ? new(camp.X, camp.Y, camp.Z) : default;
            float current = camp != null && session.RendezvousRegion == camp.RegionId
                ? Vector3.Distance(session.Rendezvous, campPoint) : float.MaxValue;
            bool townFound = false;
            Vector3 point = default;
            string name = string.Empty;
            if (campRegion != null)
                townFound = TryChooseTownNear(leader, members, campRegion, campPoint, current, null,
                    session.Rendezvous, session.RendezvousRegion, out point, out name);
            session.MeetupPlanned = true;
            session.PlannedCamp = camp;
            string where = session.RendezvousName;
            if (campRegion != null)
            {
                if (townFound && TownCanBeatCurrentMeetup(point, campPoint, current))
                {
                    Vector3 previous = session.Rendezvous;
                    string previousName = session.RendezvousName;
                    ushort previousRegion = session.RendezvousRegion;
                    session.Rendezvous = point;
                    session.RendezvousName = name;
                    session.RendezvousRegion = camp.RegionId;
                    if (TryBuildRendezvousSlots(session, members))
                        where = name;
                    else
                    {
                        session.Rendezvous = previous;
                        session.RendezvousName = previousName;
                        session.RendezvousRegion = previousRegion;
                        TryBuildRendezvousSlots(session, members);
                    }
                }
            }
            session.Phase = "Meeting up";
            session.LeaderReadyForAssembly = true;
            RebaseAttendance(session, members);
            Log.Info($"AUTONOMOUS_GROUP_MEETUP_PLANNED group={session.Id} town=\"{where}\" region={session.RendezvousRegion} " +
                     $"camp=\"{camp?.MonsterName ?? "none"}\" campRegion={camp?.RegionId ?? 0} " +
                     $"campDistance={(camp != null && camp.RegionId == session.RendezvousRegion ? (int)Vector3.Distance(session.Rendezvous, new(camp.X, camp.Y, camp.Z)) : -1)}");
            WriteSessionMetadata(session, members);
            return true;
        }
    }

    /// <summary>Every member has a usable formation slot at the meetup, and one member already in its region (the leader
    /// when it is there) can walk to its own (see AutonomousRendezvousNavigation.PartyCanUseMeetup). A slot is connected
    /// both ways to the meetup center by TryResolveFormationSlot.</summary>
    private static bool PartyCanUseMeetup(IPathfindingMgr nav, GameBot leader, GameBot[] members, Region region, Zone zone,
        Vector3 chosen, AutonomousZoneItinerary.ZoneStepBudget budget = null)
    {
        bool tight = zone?.IsDungeon == true;
        GameBot walker = leader?.CurrentRegion == region
            ? leader : members.FirstOrDefault(member => member.CurrentRegion == region);
        bool Slot(GameBot member, out Vector3 slot) => AutonomousRendezvousNavigation.TryResolveFormationSlot(
            nav, zone, chosen, DesiredFormationPoint(member, chosen, tight), out slot);
        return AutonomousRendezvousNavigation.PartyCanUseMeetup(members, walker, member => Slot(member, out _),
            member => Slot(member, out Vector3 slot) && AutonomousRendezvousNavigation.CanReachFormationSlot(nav, region,
                member.CurrentZone, zone, new Vector3(member.X, member.Y, member.Z), slot, budget));
    }

    /// <summary>Owner 2026-12-17: a town moves the meetup only when it is more than 5,000 units closer to the
    /// camp than the current one; checked before the member proofs, which used to run and then be discarded.</summary>
    public static bool TownCanBeatCurrentMeetup(Vector3 town, Vector3 camp, float current) =>
        Vector3.Distance(town, camp) + 5_000 < current;

    private static bool TryChooseTownNear(GameBot leader, GameBot[] members, Region region, Vector3 camp,
        float current, AutonomousZoneItinerary.ZoneStepBudget budget, Vector3 meetup, ushort meetupRegion,
        out Vector3 point, out string name)
    {
        point = default;
        name = string.Empty;
        GameNPC[] towns = region.Objects.OfType<GameNPC>()
            .Where(npc => npc.ObjectState == GameObject.eObjectState.Active &&
                          npc is GameMerchant or GameTrainer or GameStableMaster &&
                          (npc.Realm == leader.Realm || npc.Realm == eRealm.None) && IsTownArea(npc) &&
                          Vector3.DistanceSquared(camp, new(npc.X, npc.Y, npc.Z)) <= 80_000L * 80_000L)
            .OrderBy(npc => Vector3.DistanceSquared(camp, new(npc.X, npc.Y, npc.Z)))
            .Take(6).ToArray();
        var nav = PathfindingProvider.Instance;
        foreach (GameNPC npc in towns)
        {
            Zone zone = region.GetZone(npc.X, npc.Y);
            if (!AutonomousRendezvousNavigation.TryChoosePoint(nav, zone, new(npc.X, npc.Y, npc.Z), out Vector3 chosen)) continue;
            if (!TownCanBeatCurrentMeetup(chosen, camp, current)) continue;
            bool tight = zone?.IsDungeon == true;
            // Owner 2026-12-21: with the current meetup in this region, one search from it proves the town for the
            // whole party (one member was proven to reach it when the party formed).
            if (meetupRegion == region.ID)
            {
                Zone meetupZone = region.GetZone((int)meetup.X, (int)meetup.Y);
                bool reached = AutonomousRendezvousNavigation.PartyReachesTownThroughMeetup(
                    () => members.All(member => AutonomousRendezvousNavigation.TryResolveFormationSlot(
                        nav, zone, chosen, DesiredFormationPoint(member, chosen, tight), out _)),
                    () => AutonomousRendezvousNavigation.CanReachFormationSlot(nav, region, meetupZone, zone, meetup, chosen, budget));
                if (budget?.Deferred == true) return false;
                if (!reached) continue;
                point = chosen;
                name = TownName(npc);
                return true;
            }
            // Owner 2026-12-22: one member proves the walk, not each of them.
            bool valid = PartyCanUseMeetup(nav, leader, members, region, zone, chosen, budget);
            // A spent budget is not a failed town: stop here and let the leader retry.
            if (budget?.Deferred == true) return false;
            if (!valid) continue;
            point = chosen;
            name = TownName(npc);
            return true;
        }
        return false;
    }

    public static void ReportNoAvailableCamp(GameBot bot)
    {
        lock (Sync)
        {
            if (bot?.Group == null || !TryGetSession(bot.Group, out Session session) ||
                session.ObjectiveKind != eAutonomousObjectiveKind.GroupPve || session.Camp != null ||
                session.Phase != "Choosing group target" || ChooseLeader(session, BotMembers(session.Group)) != bot)
                return;
            session.NoCampSinceTick ??= GameLoop.GameLoopTime;
            // Only after the normal level fallback is exhausted. Do not leave
            // an assembled party waiting forever on a clock that never started.
            if (GameLoop.GameLoopTime - session.NoCampSinceTick.Value >= 120_000)
                FinishGroupTask(session, "No reachable non-grey group camp after lower-level fallbacks and two minutes of retries");
        }
    }

    /// <summary>
    /// A formed PvE party owns one target for the life of that task. Normal
    /// respawn gaps are waiting periods, not permission to send the party
    /// to a different camp or out of a dungeon.
    /// </summary>
    public static bool ShouldHoldCampThroughRespawn(Directive directive) =>
        directive?.IsDynamic == true && directive.ObjectiveKind == eAutonomousObjectiveKind.GroupPve &&
        directive.Camp != null;

    public static void ReportCampTemporarilyEmpty(GameBot bot, long waitedMilliseconds)
    {
        if (bot?.Group == null)
            return;
        lock (Sync)
        {
            if (!TryGetSession(bot.Group, out Session session) || session.Camp == null ||
                session.ObjectiveKind != eAutonomousObjectiveKind.GroupPve)
                return;
            GameBot[] members = BotMembers(session.Group);
            Log.Info("AUTONOMOUS_GROUP_CAMP_WAIT " + JsonSerializer.Serialize(new
            {
                group = session.Id,
                phase = session.Phase,
                camp = session.Camp.Id,
                target = session.Camp.MonsterName,
                zone = session.Camp.ZoneName,
                waitedSeconds = Math.Max(0, waitedMilliseconds / 1000),
                members = members.Select(member => new
                {
                    name = member.Name,
                    role = session.PveRoles.TryGetValue(MemberKey(member), out BotPveGroupRole role)
                        ? BotPartyRoles.GroupRoleLabel(role) : "unknown",
                    alive = member.IsAlive,
                    region = member.CurrentRegionID,
                    x = member.X,
                    y = member.Y,
                    z = member.Z
                }).ToArray()
            }));
        }
    }

    /// <summary>
    /// Moves the shared search anchor to another verified spawn cell for the
    /// same named objective. The camp identity and task clock never change;
    /// the leader simply takes the formation to another part of that camp.
    /// </summary>
    public static bool TryRepositionEmptyCamp(GameBot bot, string campId, Vector3 point, long waitedMilliseconds)
    {
        if (bot?.Group == null)
            return false;
        lock (Sync)
        {
            if (!TryGetSession(bot.Group, out Session session) || session.Camp?.Id != campId ||
                session.ObjectiveKind != eAutonomousObjectiveKind.GroupPve)
                return false;
            GameBot[] members = BotMembers(session.Group);
            if (ChoosePuller(session, members) != bot || !HasActivePveComposition(session, members))
                return false;

            SharedCamp previous = session.Camp;
            session.Camp = previous with
            {
                X = (int)Math.Round(point.X),
                Y = (int)Math.Round(point.Y),
                Z = (int)Math.Round(point.Z)
            };
            session.Phase = "Traveling";
            Log.Info("AUTONOMOUS_GROUP_CAMP_REPOSITIONED " + JsonSerializer.Serialize(new
            {
                group = session.Id,
                camp = previous.Id,
                target = previous.MonsterName,
                zone = previous.ZoneName,
                waitedSeconds = Math.Max(0, waitedMilliseconds / 1000),
                from = new { previous.X, previous.Y, previous.Z },
                to = new { session.Camp.X, session.Camp.Y, session.Camp.Z }
            }));
            WriteSessionMetadata(session, members);
            return true;
        }
    }

    public static HashSet<string> RejectedDungeonCamps(GameBot bot)
    {
        lock (Sync)
        {
            if (bot?.Group == null || !TryGetSession(bot.Group, out Session session))
                return new(StringComparer.Ordinal);
            foreach (string id in session.RejectedDungeonCamps.Where(pair => pair.Value <= GameLoop.GameLoopTime).Select(pair => pair.Key).ToArray())
                session.RejectedDungeonCamps.Remove(id);
            return new(session.RejectedDungeonCamps.Keys, StringComparer.Ordinal);
        }
    }

    public static void RejectDungeonCamp(GameBot bot, string campId)
    {
        RejectUnreachableCamp(bot, campId);
    }

    public static void RejectUnreachableCamp(GameBot bot, string campId, string reason = "")
    {
        if (AutonomousRealmRaid.GetView(bot?.Group) != null) return;
        lock (Sync)
        {
            if (bot?.Group == null || !TryGetSession(bot.Group, out Session session) || session.Camp?.Id != campId)
                return;
            SharedCamp rejected = session.Camp;
            if (DiagnosticLog.Allow($"camp-rejected:{session.Id}", GameLoop.GameLoopTime, GroupDiagnosticWindowMilliseconds, out int suppressed))
                Log.Info("AUTONOMOUS_GROUP_CAMP_REJECTED " + JsonSerializer.Serialize(new
                {
                    group = session.Id,
                    bot = bot.Name,
                    camp = rejected.Id,
                    target = rejected.MonsterName,
                    zone = rejected.ZoneName,
                    reason = string.IsNullOrWhiteSpace(reason) ? "Camp route was rejected" : reason,
                    region = bot.CurrentRegionID,
                    x = bot.X,
                    y = bot.Y,
                    z = bot.Z,
                    suppressed = suppressed
                }));
            session.RejectedDungeonCamps[campId] = GameLoop.GameLoopTime + 30 * 60_000;
            // Feed the shared route quarantine too: one group's rejection only lasted for that
            // group, so other groups kept drawing the same unroutable camp (2,574 rejections
            // Oct 3-5, mostly Hibernia Shrouded Isles). Three different reporters bench it.
            if (AutonomousCampRouteQuarantine.ReportFailure(campId, bot.DatabaseID))
                Log.Warn($"AUTONOMOUS_CAMP_ROUTE_QUARANTINE camp=\"{campId}\" target=\"{rejected.MonsterName}\" hours={AutonomousCampRouteQuarantine.QuarantineDuration.TotalHours:0} reason=group-camp-rejected");
            if (session.ObjectiveKind == eAutonomousObjectiveKind.GroupPve)
                AutonomousCampCompetition.ReleasePve(campId, session.Id);
            session.Camp = null;
            session.DungeonArrivalRegion = 0;
            session.DungeonInteriorStagingPoint = default;
            session.DungeonArrivalHoldUntilTick = 0;
            session.DungeonArrivalCompletedCampId = string.Empty;
            // Change the target, not the party or its already-running clock.
            if (!session.Recovery.IsRegrouping && !IsAssemblyPhase(session.Phase))
                session.Phase = "Choosing group target";
            WriteSessionMetadata(session, BotMembers(session.Group));
        }
    }

    public static void MarkGrinding(GameBot bot)
    {
        if (bot?.Group == null)
            return;
        lock (Sync)
        {
            if (!TryGetSession(bot.Group, out Session session) || session.Camp == null || session.Recovery.IsRegrouping)
                return;
            session.Phase = "Grinding";
            // Group arrivals were never recorded (2026-10-17: 618 group goal attempts had kills but no arrival), so how
            // long parties take to reach their camps could not be measured.
            if (!string.Equals(session.ArrivalLoggedCampId, session.Camp.Id, StringComparison.Ordinal))
            {
                session.ArrivalLoggedCampId = session.Camp.Id;
                GameBot[] party = BotMembers(bot.Group);
                Log.Info($"AUTONOMOUS_GROUP_ARRIVED group={session.Id} objective={session.ObjectiveKind} size={party.Length} " +
                         $"level={(party.Length == 0 ? 0 : (int)party.Average(member => member.Level))} camp=\"{session.Camp.Id}\" " +
                         $"target=\"{session.Camp.MonsterName}\" zone=\"{session.Camp.ZoneName}\" region={session.Camp.RegionId} " +
                         $"travelMinutes={(session.CampAssignedTick == 0 ? -1 : (GameLoop.GameLoopTime - session.CampAssignedTick) / 60_000.0):0.0}");
            }
            WriteSessionMetadata(session, BotMembers(bot.Group));
        }
    }

    /// <summary>The member that opens this party's pulls (route monsters included); null outside a coordinated party.</summary>
    public static GameBot PartyPuller(GameBot member)
    {
        if (member?.Group == null) return null;
        lock (Sync)
            return TryGetSession(member.Group, out Session session) ? ChoosePuller(session, BotMembers(member.Group)) : null;
    }

    public static bool IsCohesive(Directive directive)
    {
        if (AutonomousRealmRaid.GetView(directive?.Leader?.Group) != null) return true;
        if (directive?.IsDynamic != true || directive.Leader == null)
            return true;
        long now = GameLoop.GameLoopTime;
        bool rvr = directive.ObjectiveKind == eAutonomousObjectiveKind.RvR;
        // Owner 2026-11-04: a comrade waiting at its frontier keep does not hold the party (the leader fetches it).
        return BotMembers(directive.Leader.Group)
            .Where(member => member.IsAlive && CountsForPull(rvr, member.IsAlive, member.WaitingAtFrontierKeep))
            .All(member => member.CurrentRegionID == directive.Leader.CurrentRegionID &&
                (member.GetDistanceTo(directive.Leader) is var distance && distance <= CohesionRadius ||
                 AutonomousGroupMemberStall.Release(member, directive.Leader, distance, CohesionRadius, now)));
    }

    /// <summary>
    /// Owner 2026-11-01: "ognuno raggiunge con i suoi tempi e autonomamente il punto d'incontro, da lì si parte seguendo
    /// il capogruppo." A member may take a frontier passage on its own only while the party is still converging on its
    /// rendezvous ("Leader staging", "Meeting up"); once it is assembled the crossing belongs to the leader and the
    /// members follow him. Unknown phases count as assembled, so a phase added later never reopens the solo crossing.
    /// </summary>
    public static bool MemberMayCrossAlone(string phase) => phase is "Leader staging" or "Meeting up";

    /// <summary>True while the RvR party of the bot is still meeting up (before its first rendezvous is complete).</summary>
    public static bool IsAssembling(GameBot bot)
    {
        if (bot?.Group == null)
            return false;
        lock (Sync)
            return TryGetSession(bot.Group, out Session session) && session.ObjectiveKind == eAutonomousObjectiveKind.RvR &&
                   IsAssemblyPhase(session.Phase);
    }

    /// <summary>How close two rendezvous must be to count as the same one, when the party re-anchors its frontier.</summary>
    public const int RendezvousReanchorRadius = 600;

    /// <summary>
    /// Owner 2026-11-01: "se un gruppo è in una frontiera e cambia obiettivo e deve andare in un'altra frontiera è il
    /// capogruppo che deve andare al teletrasporto del proprio regno e assegnare il nuovo punto di ritrovo nella frontiera
    /// del nuovo obiettivo." So changing frontier is a new meetup, not a march: the rendezvous moves to where the
    /// medallion lands, the phase goes back to staging - the one moment a member may cross a frontier on its own - and
    /// the party converges on that landing before it walks anywhere again.
    /// </summary>
    public static bool MoveRvRRendezvous(Group group, ushort region, Vector3 point, string name)
    {
        lock (Sync)
        {
            if (!TryGetSession(group, out Session session) || session.ObjectiveKind != eAutonomousObjectiveKind.RvR)
                return false;
            if (session.RendezvousRegion == region &&
                Vector2.Distance(new Vector2(session.Rendezvous.X, session.Rendezvous.Y),
                    new Vector2(point.X, point.Y)) <= RendezvousReanchorRadius)
                return false;
            session.Rendezvous = point;
            session.RendezvousName = name;
            session.RendezvousRegion = region;
            session.Phase = "Leader staging";
            session.LeaderReadyForAssembly = false;
            session.TeleportedToRendezvous.Clear();
            session.Attendance.Reset();
            session.LeaderStagingDeadlineTick = GameLoop.GameLoopTime + LeaderStagingTimeoutMilliseconds;
            session.LeaderStagingDeadlineUtc = DateTime.UtcNow.AddMilliseconds(LeaderStagingTimeoutMilliseconds);
            TryBuildRendezvousSlots(session, BotMembers(group));
            Log.Info($"RVR_RENDEZVOUS_MOVED group={session.Id} region={region} town=\"{name}\" " +
                $"at={point.X:N0},{point.Y:N0}");
            return true;
        }
    }

    /// <summary>How far the farthest living member trails the leader; MaxValue when one is in another region.</summary>
    public static float FarthestMemberDistance(Directive directive)
    {
        GameBot leader = directive?.Leader;
        if (leader == null) return 0;
        float farthest = 0;
        long now = GameLoop.GameLoopTime;
        foreach (GameBot member in BotMembers(leader.Group))
        {
            if (!member.IsAlive || member == leader) continue;
            // Owner 2026-11-04: nor does a comrade waiting at its frontier keep (the leader fetches it).
            if (!CountsForPull(directive.ObjectiveKind == eAutonomousObjectiveKind.RvR, member.IsAlive, member.WaitingAtFrontierKeep)) continue;
            // Owner 2026-11-01: only the members that left with the party hold it. One left behind at the muster keep -
            // or in another region - used to report an infinite distance, and the party stood still waiting for it.
            if (directive.ObjectiveKind == eAutonomousObjectiveKind.RvR &&
                !AutonomousGroupMarchRoster.IsDeparted(leader.Group, member)) continue;
            if (member.CurrentRegionID != leader.CurrentRegionID) return float.MaxValue;
            float distance = member.GetDistanceTo(leader);
            // A member stuck for 45 seconds no longer holds the group (see AutonomousGroupMemberStall).
            // The RvR patrol uses the compact pace (HoldForOwnGroup), so it uses the compact stall radius.
            if (AutonomousGroupMemberStall.Release(member, leader, distance,
                    AutonomousGroupPace.StallRadius(compact: directive.ObjectiveKind == eAutonomousObjectiveKind.RvR), now)) continue;
            farthest = Math.Max(farthest, distance);
        }
        return farthest;
    }

    public static bool IsRecovering(GameBot bot)
    {
        if (bot?.IsAutonomousWorldBot != true || bot.IsTemporaryGroupHelper || bot.IsPlayerLedGroup || bot.Group == null)
            return false;
        lock (Sync)
            return TryGetSession(bot.Group, out Session session) && session.Recovery.IsRegrouping;
    }

    /// <summary>Owner 2026-11-26: a finished RvR event keeps the party at its border keep until every member is there; no new event
    /// may recruit it before that regroup is complete.</summary>
    public static bool IsReturningToBorderKeep(GameBot bot)
    {
        if (bot?.Group == null)
            return false;
        lock (Sync)
            return TryGetSession(bot.Group, out Session session) && session.ReturnToBorderKeep;
    }

    public static bool IsInitialMeetup(GameBot bot)
    {
        if (bot?.IsAutonomousWorldBot != true || bot.IsTemporaryGroupHelper || bot.IsPlayerLedGroup || bot.Group == null)
            return false;
        lock (Sync)
            return TryGetSession(bot.Group, out Session session) && IsAssemblyPhase(session.Phase);
    }

    /// <summary>
    /// The group coordinator, rather than the individual watchdog, owns every
    /// intentional stationary phase.  Active travel and ordinary grinding are
    /// deliberately excluded so genuine route stalls remain recoverable.
    /// </summary>
    public static bool ProtectsFromIndividualWatchdog(GameBot bot)
    {
        if (bot?.IsAutonomousWorldBot != true || bot.IsTemporaryGroupHelper ||
            bot.IsPlayerLedGroup)
            return false;
        // Solo actors can never hold a session. Answer without the global
        // coordinator lock, which every grouped actor's Pulse also contends for.
        if (bot.Group == null)
            return false;
        lock (Sync)
        {
            // Membership can change between the brain thread and coordinator.
            // Capture once: a second property read could become null mid-check.
            Group group = bot.Group;
            if (group == null || !Sessions.TryGetValue(group, out Session session))
                return false;
            // Support members need not earn individual XP/coin or move while
            // their intact party advances. Observe the shared outcome at most
            // once per five seconds; never let a distant stranded member borrow
            // this protection, and never extend a genuinely idle party forever.
            GameBot[] party = BotMembers(group);
            if (session.ObjectiveKind == eAutonomousObjectiveKind.GroupPve &&
                session.Phase is "Traveling" or "Grinding" && HasActivePveComposition(session, party))
            {
                long now = GameLoop.GameLoopTime;
                GameBot anchor = ChooseLeader(session, party);
                if (anchor != null && now >= session.SharedWatchdogSampleTick)
                {
                    long experience = party.Sum(member => member.PersistentRecord?.Experience ?? 0L);
                    Vector3 position = new(anchor.X, anchor.Y, anchor.Z);
                    if (session.SharedWatchdogProgressTick == 0 || experience != session.SharedWatchdogExperience ||
                        anchor.CurrentRegionID != session.SharedWatchdogRegion ||
                        Vector3.DistanceSquared(position, session.SharedWatchdogPosition) >= 96 * 96)
                    {
                        session.SharedWatchdogProgressTick = now;
                        session.SharedWatchdogPosition = position;
                        session.SharedWatchdogRegion = anchor.CurrentRegionID;
                    }
                    session.SharedWatchdogExperience = experience;
                    session.SharedWatchdogSampleTick = now + 5_000;
                }
                if (anchor != null && HasRecentSharedWatchdogProgress(now, session.SharedWatchdogProgressTick,
                    bot.CurrentRegionID == anchor.CurrentRegionID, bot.GetDistanceTo(anchor)))
                    return true;
            }
            // A waiting leader is not the stranded member. The shared task
            // deadline and the missing member's watchdog still terminate a
            // genuinely failed party; do not teleport its anchor away first.
            // Owner 2026-11-25: the PvE hold now says "PvE: waiting for group members"; the old wording stays accepted for a
            // state saved before the change.
            if (session.ObjectiveKind == eAutonomousObjectiveKind.GroupPve &&
                session.Phase is "Traveling" or "Grinding" && bot == ChooseLeader(session, BotMembers(group)) &&
                (bot.PersistentRecord?.Activity == "Waiting for group members" ||
                 bot.PersistentRecord?.Activity == AutonomousGroupStatusText.PveHoldActivity))
                return true;
            if (session.ObjectiveKind == eAutonomousObjectiveKind.GroupPve &&
                bot.CurrentRegionID == session.DungeonExteriorRegion &&
                bot.PersistentRecord?.Activity == "Staged outside dungeon" &&
                session.DungeonExteriorSlots.TryGetValue(MemberKey(bot), out Vector3 stagedSlot) &&
                AutonomousRendezvousAttendance.IsAtSlot(new(bot.X, bot.Y, bot.Z), stagedSlot))
                return true;
            if (session.ObjectiveKind == eAutonomousObjectiveKind.GroupPve &&
                session.Phase == "Traveling" &&
                bot.PersistentRecord?.Activity == "Waiting for group leader after crossing")
                return true;
            bool combatActive = BotMembers(group).Any(member => member.InCombat || member.IsAttacking ||
                (member.Brain as BotBrain)?.HasAggro == true);
            return IsProtectedWatchdogPhase(session.Phase, session.Recovery.IsRegrouping,
                session.RecoveringBetweenPulls, combatActive);
        }
    }

    public static bool IsProtectedWatchdogPhase(string phase, bool regrouping,
        bool recoveringBetweenPulls, bool combatActive) =>
        IsAssemblyPhase(phase) || regrouping || recoveringBetweenPulls || combatActive ||
        phase is "Choosing group target" or "Waiting for resurrection";

    /// <summary>
    /// Owner 2026-10-29: three parties stood 15 to 58 minutes at their camps (muryan, cyclops scout, giant boar) with no experience, the
    /// puller pulling or in its ordinary fallback, every gate open. The individual watchdog never ended them: while any member is in
    /// combat (a shot that hit, a monster in an aggro list) all members are protected, and a pull that draws nothing keeps
    /// somebody "in combat" for ever. A party in the Grinding phase without shared progress (experience, the leader moving) for this
    /// long (ten minutes) gives its camp up and chooses another target.
    /// </summary>
    public const int IdleCampGiveUpSeconds = 10 * 60;

    public static bool ShouldGiveUpIdleCamp(string phase, long idleSeconds) =>
        phase == "Grinding" && idleSeconds >= IdleCampGiveUpSeconds;

    /// <summary>Owner 2026-11-27: the early idle-camp check outside the pull-hold path is PvE-only; RvR keeps the
    /// original pull-hold rule in TraceGroupPullHold.</summary>
    public static bool ShouldGiveUpIdlePveCamp(eAutonomousObjectiveKind objectiveKind, string phase, long idleSeconds) =>
        objectiveKind == eAutonomousObjectiveKind.GroupPve && ShouldGiveUpIdleCamp(phase, idleSeconds);

    public static bool HasRecentSharedWatchdogProgress(long now, long progressTick, bool sameRegion, int distance) =>
        sameRegion && distance <= CohesionRadius && progressTick > 0 && now >= progressTick &&
        now - progressTick < 15 * 60_000L;

    public static void EndPvePartyBeforeIndividualRecovery(GameBot bot, string reason)
    {
        if (bot?.IsAutonomousWorldBot != true || bot.IsPlayerLedGroup || bot.Group == null) return;
        if (AutonomousRealmRaid.GetView(bot.Group) != null) return;
        lock (Sync)
        {
            if (TryGetSession(bot.Group, out Session session) && !session.Ending &&
                session.ObjectiveKind == eAutonomousObjectiveKind.GroupPve)
                FinishGroupTask(session, $"Verified individual recovery for {bot.Name}: {reason}");
        }
    }

    public static bool CanCrossDungeonEntrance(GameBot bot, Directive directive, DbZonePoint crossing,
        out string reason)
    {
        reason = string.Empty;
        if (AutonomousRealmRaid.GetView(bot?.Group) != null) return true;
        if (bot?.Group == null || directive?.IsDynamic != true || directive.Camp?.IsDungeon != true ||
            crossing == null || crossing.TargetRegion != directive.Camp.RegionId ||
            crossing.SourceRegion == crossing.TargetRegion)
            return true;

        // Owner 2026-11-01: the crossing itself is refused, so a stale directive cannot walk a frontier party into a
        // dungeon even if the camp survived a restart. Owner 2026-12-07: no exception, relic duty included.
        if (AutonomousRvrDungeonGuard.ShouldReturnToFrontier(AutonomousObjectiveAssignments.KindFor(bot), crossing.TargetRegion))
        {
            reason = "This party fights in the frontier, never in a dungeon";
            return false;
        }

        lock (Sync)
        {
            if (!TryGetSession(bot.Group, out Session session) || session.Id != directive.GroupId)
                return false;
            GameBot[] members = BotMembers(bot.Group).Where(member => member.IsAlive).ToArray();
            var transit = members.Select(member => new AutonomousDungeonPolicy.GroupTransitMember(
                member.CurrentRegionID, new(member.X, member.Y, member.Z), member.IsOnStableMasterRoute)).ToArray();
            bool ready = AutonomousDungeonPolicy.GroupReadyForDungeonEntrance(crossing.SourceRegion,
                crossing.TargetRegion, new(crossing.SourceX, crossing.SourceY, crossing.SourceZ), transit);
            if (!ready)
            {
                int staged = transit.Count(member => member.Region == crossing.SourceRegion &&
                    Vector2.DistanceSquared(new(member.Position.X, member.Position.Y),
                        new(crossing.SourceX, crossing.SourceY)) <=
                    AutonomousDungeonPolicy.DungeonEntranceStagingRadius *
                    AutonomousDungeonPolicy.DungeonEntranceStagingRadius);
                reason = $"Waiting outside for the complete party ({staged}/{members.Length} staged)";
                return false;
            }

            if (session.DungeonArrivalRegion != crossing.TargetRegion)
            {
                session.DungeonArrivalRegion = crossing.TargetRegion;
                session.DungeonInteriorStagingPoint = new(crossing.TargetX, crossing.TargetY, crossing.TargetZ);
                session.DungeonArrivalHoldUntilTick = 0;
                Log.Info($"AUTONOMOUS_GROUP_DUNGEON_ENTRY_STARTED group={session.Id} dungeon={crossing.TargetRegion} " +
                         $"members={members.Length} source={crossing.SourceRegion}:{crossing.SourceX},{crossing.SourceY},{crossing.SourceZ}");
            }
            return true;
        }
    }

    public static bool TryGetDungeonExteriorStaging(GameBot bot, Directive directive, DbZonePoint crossing,
        out Vector3 staging)
    {
        staging = default;
        if (AutonomousRealmRaid.GetView(bot?.Group) != null) return false;
        if (bot?.Group == null || directive?.IsDynamic != true || directive.Camp?.IsDungeon != true ||
            crossing == null || crossing.SourceRegion == crossing.TargetRegion ||
            crossing.TargetRegion != directive.Camp.RegionId || bot == directive.Leader)
            return false;
        lock (Sync)
        {
            if (!TryGetSession(bot.Group, out Session session) || session.Id != directive.GroupId)
                return false;
            GameBot[] members = BotMembers(bot.Group).Where(member => member.IsAlive)
                .OrderBy(MemberKey).ToArray();
            if (members.Any(member => member.CurrentRegionID == crossing.TargetRegion))
                return false;
            if (session.DungeonExteriorEdge != crossing.Id || session.DungeonExteriorRegion != crossing.SourceRegion)
            {
                session.DungeonExteriorEdge = crossing.Id;
                session.DungeonExteriorRegion = crossing.SourceRegion;
                session.DungeonExteriorSlots.Clear();
            }
            if (session.DungeonExteriorSlots.TryGetValue(MemberKey(bot), out staging))
                return true;
            int index = Array.IndexOf(members, bot);
            Region sourceRegion = WorldMgr.GetRegion(crossing.SourceRegion);
            Zone zone = sourceRegion?.GetZone(crossing.SourceX, crossing.SourceY);
            if (index < 0 || zone == null)
                return false;
            Vector3 rawCenter = new(crossing.SourceX, crossing.SourceY, crossing.SourceZ);
            if (!AutonomousRendezvousNavigation.TryChooseFixedPoint(PathfindingProvider.Instance,
                    zone, rawCenter, out Vector3 center))
                return false;
            double angle = Math.PI * 2d * index / Math.Max(1, members.Length);
            int radius = 230 + (Math.Abs(crossing.Id) % 4) * 25;
            Vector3 desired = new(center.X + (float)(Math.Cos(angle) * radius),
                center.Y + (float)(Math.Sin(angle) * radius), center.Z);
            if (!AutonomousRendezvousNavigation.TryResolveFormationSlot(PathfindingProvider.Instance,
                    zone, center, desired, out staging))
                return false;
            session.DungeonExteriorSlots[MemberKey(bot)] = staging;
            return true;
        }
    }

    public static bool ShouldHoldDungeonArrival(GameBot bot, Directive directive, out string reason)
    {
        reason = string.Empty;
        if (AutonomousRealmRaid.GetView(bot?.Group) != null) return false;
        if (bot?.Group == null || directive?.IsDynamic != true || directive.Camp?.IsDungeon != true ||
            bot.CurrentRegionID != directive.Camp.RegionId || directive.GroupCombatActive)
            return false;

        lock (Sync)
        {
            if (!TryGetSession(bot.Group, out Session session) || session.Id != directive.GroupId)
                return false;
            if (string.Equals(session.DungeonArrivalCompletedCampId, directive.Camp.Id, StringComparison.Ordinal))
                return false;
            GameBot[] members = BotMembers(bot.Group).Where(member => member.IsAlive).ToArray();
            int inside = members.Count(member => member.CurrentRegionID == directive.Camp.RegionId);
            if (inside < members.Length)
            {
                reason = $"Holding at the inside arrival point while the party loads ({inside}/{members.Length} inside)";
                return true;
            }

            Vector3 staging = session.DungeonInteriorStagingPoint;
            if (staging != default)
            {
                var transit = members.Select(member => new AutonomousDungeonPolicy.GroupTransitMember(
                    member.CurrentRegionID, new(member.X, member.Y, member.Z), member.IsOnStableMasterRoute)).ToArray();
                if (!AutonomousDungeonPolicy.GroupReadyAtInteriorStaging(
                        directive.Camp.RegionId, staging, transit))
                {
                    int staged = transit.Count(member => member.Region == directive.Camp.RegionId &&
                        Math.Abs(member.Position.Z - staging.Z) <= 500 &&
                        Vector2.DistanceSquared(new(member.Position.X, member.Position.Y),
                            new(staging.X, staging.Y)) <= 350 * 350);
                    reason = $"Gathering at the protected inside staging point ({staged}/{members.Length} ready)";
                    return true;
                }
            }

            if (session.DungeonArrivalRegion != directive.Camp.RegionId)
                session.DungeonArrivalRegion = directive.Camp.RegionId;
            session.DungeonArrivalHoldUntilTick = session.DungeonArrivalHoldUntilTick == 0
                ? GameLoop.GameLoopTime + 5_000
                : session.DungeonArrivalHoldUntilTick;
            bool upkeepSettling = members.Any(member => member.IsCasting) ||
                                  GameLoop.GameLoopTime < session.DungeonArrivalHoldUntilTick;
            bool recovered = MembersFullyRecovered(members);
            if (upkeepSettling || !recovered)
            {
                reason = upkeepSettling
                    ? "Party is rebuffing and settling pets before the first pull"
                    : "Party is restoring HP, power, and endurance before the first pull";
                return true;
            }

            session.DungeonArrivalRegion = 0;
            session.DungeonInteriorStagingPoint = default;
            session.DungeonArrivalHoldUntilTick = 0;
            session.DungeonArrivalCompletedCampId = directive.Camp.Id;
            Log.Info($"AUTONOMOUS_GROUP_DUNGEON_READY group={session.Id} dungeon={directive.Camp.RegionId} members={members.Length}");
            return false;
        }
    }

    public static bool TryGetDungeonInteriorStaging(GameBot bot, Directive directive, out Vector3 staging)
    {
        staging = default;
        if (bot?.Group == null || directive?.IsDynamic != true || directive.Camp?.IsDungeon != true)
            return false;
        lock (Sync)
        {
            return TryGetSession(bot.Group, out Session session) &&
                   session.Id == directive.GroupId &&
                   session.DungeonArrivalRegion == directive.Camp.RegionId &&
                   (staging = session.DungeonInteriorStagingPoint) != default;
        }
    }

    public static bool IsCompletingDungeonEntry(GameBot bot, Directive directive)
    {
        if (bot?.Group == null || directive?.IsDynamic != true || directive.Camp?.IsDungeon != true ||
            bot.CurrentRegionID == directive.Camp.RegionId)
            return false;
        lock (Sync)
            return TryGetSession(bot.Group, out Session session) && session.Id == directive.GroupId &&
                session.DungeonArrivalRegion == directive.Camp.RegionId &&
                BotMembers(bot.Group).Any(member => member.CurrentRegionID == directive.Camp.RegionId);
    }

    public static void MarkCombatObserved(Group group)
    {
        if (group == null) return;
        lock (Sync)
        {
            if (!Sessions.TryGetValue(group, out Session session)) return;
            session.CombatObserved = true;
            session.RecoveringBetweenPulls = false;
        }
    }

    /// <summary>
    /// A non-puller can be the first party member to see a mandatory dungeon
    /// corridor blocker (normally the leader at the front of the formation).
    /// Give that real NPC to the locked PvE puller so the party does not wait
    /// forever with the tank following a stationary leader.  Combat, damage,
    /// aggro, death and loot continue through the normal BotBrain.
    /// </summary>
    public static bool TryHandoffDungeonBlocker(GameBot reporter, GameNPC blocker, out GameBot puller)
    {
        puller = null;
        if (reporter?.Group == null || blocker?.IsAlive != true ||
            reporter.IsAutonomousWorldBot != true || reporter.IsTemporaryGroupHelper)
            return false;

        lock (Sync)
        {
            if (!TryGetSession(reporter.Group, out Session session))
                return false;

            GameBot[] members = BotMembers(session.Group);
            puller = ChoosePuller(session, members);
            if (puller == null || puller.Brain is not BotBrain ||
                !AutonomousDungeonPolicy.CanHandoffRouteBlocker(
                    session.ObjectiveKind == eAutonomousObjectiveKind.GroupPve,
                    session.Phase, members.Length,
                    HasActivePveComposition(session, members),
                    puller != reporter, puller.IsAlive,
                    puller.CurrentRegionID == reporter.CurrentRegionID,
                    puller.IsOnStableMasterRoute))
            {
                puller = null;
                return false;
            }
        }

        // This retains every normal between-pull gate: the current locked
        // roster, no casualty, full resources, tight formation, and tank puller.
        if (!CanInitiateNewPull(puller, corridorBlocker: true) || puller.Brain is not BotBrain brain)
        {
            puller = null;
            return false;
        }

        bool savageMeleePull = SavageBotCombatPolicy.MustMeleePull(
            (eCharacterClass)puller.CharacterClass.ID);
        if (savageMeleePull && puller.TargetObject == blocker &&
            brain.GetBaseAggroAmount(blocker) > 0 &&
            brain.FSM.GetCurrentState()?.StateType == eFSMStateType.AGGRO)
            return true;
        // An actual fight has priority over a follower's corridor report.
        // Never replace a Savage's current enemy with a new elective pull.
        if (savageMeleePull && (brain.HasAggro || puller.InCombat || puller.IsAttacking))
        {
            puller = null;
            return false;
        }
        if (savageMeleePull &&
            AutonomousWorldBotController.IsSavageMeleePullHandoffCoolingDown(puller, blocker))
        {
            puller = null;
            return false;
        }
        if (AutonomousDefensivePull.TryBegin(puller, blocker)) return true;
        puller.TargetObject = blocker;
        brain.AddToAggroList(blocker, Math.Max(25, blocker.EffectiveLevel * 10));
        brain.CommitDungeonPull(blocker);
        brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
        if (savageMeleePull)
        {
            AutonomousWorldBotController.QueueSavageMeleePullHandoff(puller, blocker);
            brain.NextThinkTick = GameLoop.GameLoopTime;
        }
        MarkCombatObserved(puller.Group);
        return true;
    }

    /// <summary>
    /// Owner 2026-11-26: a finished RvR event (or a wiped force) returns the whole party to the border keep of its region before
    /// a new objective, even when nobody died. The released wait at the gate; the leader is the anchor and the members follow it.
    /// </summary>
    private static void ResumeRegroupAfterSiege(Session session, GameBot[] members, string why)
    {
        if (session.ObjectiveKind != eAutonomousObjectiveKind.RvR || members.Length == 0)
            return;
        // Owner 2026-11-26: the return-to-border-keep regroup is started even when the event caused no casualty.
        session.Recovery.BeginReturn();
        session.Phase = "Regrouping";
        session.LeaderReadyForAssembly = false;
        session.RecoveryRendezvousChosen = false;
        session.RegroupAtKeep = false;
        // Owner 2026-11-26: a finished event returns the party to the border keep of the event region, even when no one died.
        session.ReturnToBorderKeep = true;
        session.TeleportedToRendezvous.Clear();
        session.HeldUnreachableMembers.Clear();
        session.UnreachableSince.Clear();
        session.UnreachableRetried.Clear();
        ChooseRecoveryRendezvous(session, members[0].Realm);
        Log.Info($"RVR_REGROUP_RESUMED_AFTER_SIEGE group={session.Id} why={why} rendezvous={session.RendezvousRegion}:" +
                 $"{(int)session.Rendezvous.X},{(int)session.Rendezvous.Y} waitingAtKeep={members.Count(m => m.IsAlive && m.WaitingAtFrontierKeep)}");
    }

    public static bool IsAssemblyPhase(string phase) =>
        phase is "Leader staging" or "Meeting up";

    // A casualty regroup must travel to the rendezvous before the party can
    // recover together. Holding for full resources here strands survivors in
    // the dungeon after their released group members return to town.
    // Owner 2026-11-06: an RvR party does not stop to rest before it goes on (pull recovery belongs to the PvE puller). Its flag was
    // only recomputed outside a regroup, so a stale "true" held two wiped parties at their border keep for an hour.
    public static bool ShouldPauseForGroupPullRecovery(string phase, bool groupCombatActive,
        bool recoveringBetweenPulls, bool rvr = false) =>
        !rvr && phase != "Regrouping" && !IsAssemblyPhase(phase) &&
        (groupCombatActive || recoveringBetweenPulls);

    public static string PhaseAfterCasualty(string previousPhase, bool regrouping) =>
        regrouping ? "Regrouping" : previousPhase is "Traveling" or "Grinding" or "Choosing group target"
            ? previousPhase : "Traveling";

    public static bool HasLeaderStagingTimedOut(string phase, long deadlineTick, long nowTick) =>
        phase == "Leader staging" && deadlineTick > 0 && nowTick >= deadlineTick;

    public static int PreferredPullerIndex(IReadOnlyList<BotPartyRole> roles, int leaderIndex)
    {
        if (roles == null || roles.Count == 0)
            return -1;
        if (leaderIndex >= 0 && leaderIndex < roles.Count && roles[leaderIndex] == BotPartyRole.Tank)
            return leaderIndex;
        for (int index = 0; index < roles.Count; index++)
            if (roles[index] == BotPartyRole.Tank)
                return index;
        return Math.Clamp(leaderIndex, 0, roles.Count - 1);
    }

    public static int PreferredPveTankSlot(IReadOnlyList<int> tankLevels, bool levelFiftyGroup,
        Random random = null)
    {
        if (tankLevels == null || tankLevels.Count == 0)
            return -1;
        int highestLevel = levelFiftyGroup ? int.MinValue : tankLevels.Max();
        int[] eligible = Enumerable.Range(0, tankLevels.Count)
            .Where(index => levelFiftyGroup || tankLevels[index] == highestLevel)
            .ToArray();
        return eligible[(random ?? Random.Shared).Next(eligible.Length)];
    }

    /// <summary>At most eight actors; catches a death even between coordinator pulses.
    /// Proactive pulls use 90/80/80 readiness, but an active post-combat
    /// recovery episode still runs to full. Attacked-by-enemy responses are
    /// never gated here.</summary>
    public static bool CanInitiateNewPull(GameBot bot, bool corridorBlocker = false)
    {
        if (bot?.IsAutonomousWorldBot != true || bot.IsTemporaryGroupHelper || bot.IsPlayerLedGroup || bot.Group == null)
            return true;
        lock (Sync)
        {
            Group group = bot.Group;
            if (group == null || !Sessions.TryGetValue(group, out Session session))
                return false;
            // Waiting expedition parties may defend themselves, but cannot
            // initiate a fresh pull ahead of the staging/landing order.
            if (AutonomousRealmRaid.GetTravelView(bot) is { } expedition)
            {
                if (expedition.Hold && !(corridorBlocker && expedition.Crossing)) return false;
                // Only locally present living members take part in puller
                // selection. A casualty or reinforcement across the world is
                // not a veto on every surviving party's combat.
                var expeditionPuller = ChoosePuller(session, BotMembers(group));
                return bot == expeditionPuller && bot.HealthPercent >= 70;
            }
            GameBot[] members = BotMembers(group);
            GameBot leader = ChooseLeader(session, members);
            GameBot puller = ChoosePuller(session, members);
            if (leader == null) return false;
            bool combatActor = AutonomousRvrStaging.UsesIndependentCombatActors(session.ObjectiveKind) || bot == puller;
            // Owner 2026-11-04: in an RvR party a living comrade parked at its frontier keep waiting for the leader does not
            // count for cohesion or readiness; the leader's fetch step goes for it. It used to veto every new step, so the
            // leader stood "Holding group formation" while the comrade waited for it (ten such leaders in the run of 09:10).
            GameBot[] pullMembers = PullMembers(session.ObjectiveKind, members);
            return !IsAssemblyPhase(session.Phase) && !session.Recovery.IsRegrouping && combatActor &&
                !session.Recovery.HasCasualty(RecoveryMembers(session, members, false)) &&
                !session.RecoveringBetweenPulls && MembersReadyForPull(pullMembers, MinimumPullMembers(pullMembers.Length, members.Length)) &&
                (session.ObjectiveKind != eAutonomousObjectiveKind.GroupPve ||
                    HasActivePveComposition(session, members)) &&
                pullMembers.Length >= MinimumPullMembers(pullMembers.Length, members.Length) && pullMembers.All(member => !member.IsOnStableMasterRoute &&
                    member.CurrentRegionID == leader.CurrentRegionID &&
                    // Owner 2026-11-06: a member that trails beyond the radius and makes no progress for 45 seconds no longer holds
                    // the leader (AutonomousGroupMemberStall), and after three minutes it is moved to the leader. The march gates
                    // (IsCohesive, FarthestMemberDistance) already did this; this one did not, so Eilinaena's party stood more than
                    // ten minutes at the Cruachan Gorge / Connacht pass, the leader waiting and seven members not walking.
                    (member.GetDistanceTo(leader) is var distance &&
                        distance <= PullCohesionRadius(corridorBlocker, bot.CurrentZone?.IsDungeon == true) ||
                     AutonomousGroupMemberStall.Release(member, leader, distance,
                        PullCohesionRadius(corridorBlocker, bot.CurrentZone?.IsDungeon == true), GameLoop.GameLoopTime)));
        }
    }

    /// <summary>Seconds since the party last made shared progress (experience gained, or the leader moved 96 units), or -1 when
    /// it is not tracked: a party whose leader waits while its puller fights is not idle.</summary>
    public static long GroupIdleSeconds(GameBot bot)
    {
        if (bot?.Group == null) return -1;
        lock (Sync)
        {
            if (!Sessions.TryGetValue(bot.Group, out Session session) || session.SharedWatchdogProgressTick == 0) return -1;
            return Math.Max(0, (GameLoop.GameLoopTime - session.SharedWatchdogProgressTick) / 1000);
        }
    }

    /// <summary>
    /// Why the party's puller cannot start a fight now: the same gates as <see cref="CanInitiateNewPull"/>, named, for the
    /// pull-hold trace (diagnostics only). Run 2026-10-28: two Midgard parties of 5 and 6 stood 30 minutes at their Vanern Swamp
    /// camps, unhurt and within 100 units of each other, until the watchdog ended both tasks with 28 and 33 minutes left.
    /// </summary>
    public static string DescribePullVeto(GameBot bot, out string puller)
    {
        puller = string.Empty;
        if (bot?.Group == null) return "no-group";
        lock (Sync)
        {
            Group group = bot.Group;
            if (group == null || !Sessions.TryGetValue(group, out Session session)) return "no-session";
            GameBot[] members = BotMembers(group);
            GameBot leader = ChooseLeader(session, members);
            GameBot designated = ChoosePuller(session, members);
            puller = designated?.Name ?? "none";
            if (leader == null) return "no-leader";
            List<string> reasons = new();
            if (IsAssemblyPhase(session.Phase)) reasons.Add("assembly");
            if (session.Recovery.IsRegrouping)
            {
                reasons.Add("regrouping");
                // Which member keeps the regroup open (the conditions of AutonomousGroupRecoveryState.TryComplete), diagnostics only.
                foreach (AutonomousGroupRecoveryState.Member m in RecoveryMembers(session, members, true))
                {
                    GameBot who = members.FirstOrDefault(b => (b.DatabaseID > 0 ? b.DatabaseID : b.ObjectID) == m.Id);
                    List<string> unmet = new();
                    if (!m.Alive) unmet.Add("dead");
                    if (m.Returning) unmet.Add("returning");
                    if (m.Riding) unmet.Add("riding");
                    if (!m.AtRendezvous) unmet.Add("notAtRendezvous");
                    if (m.Busy) unmet.Add("busy");
                    if (!m.ResourcesReady) unmet.Add("resources");
                    if (unmet.Count > 0)
                        reasons.Add($"regroupWaitsFor({who?.Name} {string.Join("+", unmet)} hp={who?.HealthPercent} power={who?.ManaPercent} end={who?.EndurancePercent} region={who?.CurrentRegionID} at={who?.X},{who?.Y},{who?.Z} " +
                                     $"activity=\"{who?.PersistentRecord?.Activity}\" waitingAtKeep={who?.WaitingAtFrontierKeep} returning={who?.IsReturningAfterRelease} " +
                                     $"stableRoute={who?.IsOnStableMasterRoute} moving={who?.IsMoving} resting={who?.IsRecoveryResting} " +
                                     $"slot={(who != null && session.RendezvousSlots.TryGetValue(MemberKey(who), out Vector3 mySlot) ? $"{(int)mySlot.X},{(int)mySlot.Y},{(int)mySlot.Z} distance={(int)who.GetDistanceTo(new Point3D(mySlot.X, mySlot.Y, mySlot.Z))}" : "none")} isLeader={who == leader})");
                }
                if (!session.LeaderReadyForAssembly) reasons.Add("leaderNotReadyForAssembly");
                reasons.Add($"rendezvous={session.RendezvousRegion}:{(int)session.Rendezvous.X},{(int)session.Rendezvous.Y}");
            }
            if (session.Recovery.HasCasualty(RecoveryMembers(session, members, false))) reasons.Add("casualty");
            if (session.RecoveringBetweenPulls) reasons.Add("recoveringBetweenPulls");
            foreach (GameBot member in members)
            {
                if (!CountsForPull(session.ObjectiveKind == eAutonomousObjectiveKind.RvR, member.IsAlive, member.WaitingAtFrontierKeep))
                    continue;
                if (!ReadyForGroupPull(member.HealthPercent, member.ManaPercent, member.EndurancePercent, member.MaxMana > 0))
                    reasons.Add($"notReady({member.Name} {member.ClassName} hp={member.HealthPercent} power={member.ManaPercent} end={member.EndurancePercent} resting={member.IsRecoveryResting})");
                if (member.IsOnStableMasterRoute) reasons.Add($"stableRoute({member.Name})");
                if (member.CurrentRegionID != leader.CurrentRegionID) reasons.Add($"otherRegion({member.Name})");
                else if (member.GetDistanceTo(leader) > PullCohesionRadius(false, bot.CurrentZone?.IsDungeon == true))
                    reasons.Add($"far({member.Name} {member.GetDistanceTo(leader)} at={member.X},{member.Y},{member.Z} activity=\"{member.PersistentRecord?.Activity}\" moving={member.IsMoving})");
            }
            if (session.ObjectiveKind == eAutonomousObjectiveKind.GroupPve && !HasActivePveComposition(session, members))
                reasons.Add("composition");
            if (members.Length < 2) reasons.Add("alone");
            // The gates CanInitiateNewPull checks that the loop above does not name (diagnostics only).
            if (!(AutonomousRvrStaging.UsesIndependentCombatActors(session.ObjectiveKind) || bot == designated))
                reasons.Add($"notCombatActor(designatedPuller={puller})");
            GameBot[] counted = PullMembers(session.ObjectiveKind, members);
            if (counted.Length < MinimumPullMembers(counted.Length, members.Length))
                reasons.Add($"fewCounted({counted.Length}/{members.Length})");
            return reasons.Count == 0 ? "none" : string.Join(",", reasons);
        }
    }

    /// <summary>
    /// The pull gates as the designated puller itself sees them (diagnostics only). Run 2026-10-28: a party stood 30 minutes at
    /// its camp, the leader holding and the puller following the leader, while <see cref="DescribePullVeto"/> named no gate.
    /// </summary>
    public static string DescribePullerView(GameBot bot, out string designatedPuller)
    {
        designatedPuller = string.Empty;
        if (bot?.Group == null) return "no-group";
        lock (Sync)
        {
            if (!Sessions.TryGetValue(bot.Group, out Session session)) return "no-session";
            GameBot[] members = BotMembers(bot.Group);
            GameBot leader = ChooseLeader(session, members);
            GameBot designated = ChoosePuller(session, members);
            designatedPuller = designated?.Name ?? "none";
            return $"canInitiate={CanInitiateNewPull(bot)} isDesignated={bot == designated} sessionPuller={session.Puller?.Name ?? "none"} " +
                   $"leader={leader?.Name ?? "none"} phase={session.Phase} assembly={IsAssemblyPhase(session.Phase)} " +
                   $"regrouping={session.Recovery.IsRegrouping} recoveringBetweenPulls={session.RecoveringBetweenPulls} " +
                   $"casualty={session.Recovery.HasCasualty(RecoveryMembers(session, members, false))} " +
                   $"membersReady={MembersReadyForPull(members)} composition={HasActivePveComposition(session, members)} " +
                   $"defensivePull={UsesDefensivePullGroup(bot.Group)} " +
                   $"distanceToLeader={(leader == null ? -1 : (int)bot.GetDistanceTo(leader))} " +
                   $"members={members.Length} maxMemberDistance={(leader == null ? -1 : (int)members.Max(member => member.GetDistanceTo(leader)))} " +
                   $"otherRegion={(leader == null ? -1 : members.Count(member => member.CurrentRegionID != leader.CurrentRegionID))} " +
                   $"stableRoute={members.Count(member => member.IsOnStableMasterRoute)} expedition={AutonomousRealmRaid.GetTravelView(bot) != null} " +
                   $"independentActors={AutonomousRvrStaging.UsesIndependentCombatActors(session.ObjectiveKind)} cohesionRadius={PullCohesionRadius(false, bot.CurrentZone?.IsDungeon == true)} " +
                   $"hp={bot.HealthPercent} power={bot.ManaPercent} end={bot.EndurancePercent} aggro={(bot.Brain as BotBrain)?.HasAggro}";
        }
    }

    // A corridor monster can separate followers from their leader by more than
    // the normal 500-unit formation radius. Let the designated tank clear that
    // obstruction; otherwise nobody may cross it to satisfy the pull gate.
    // Ordinary camp pulls, full resources, locked roles and casualty gates stay intact.
    public static int PullCohesionRadius(bool corridorBlocker, bool inDungeon) =>
        corridorBlocker && inDungeon ? 1100 : CohesionRadius;

    private static AutonomousGroupRecoveryState.Member[] RecoveryMembers(Session session, GameBot[] members, bool readiness) =>
        members.Select(member => new AutonomousGroupRecoveryState.Member(
            member.DatabaseID > 0 ? member.DatabaseID : member.ObjectID,
            member.PersistentRecord?.DeathCount ?? 0, member.IsAlive, member.IsReturningAfterRelease || member.WaitingAtFrontierKeep,
            member.IsOnStableMasterRoute, !readiness || AtRendezvous(session, member),
            // Friendly buffs/songs may keep pulsing while formed up; they must
            // not keep an otherwise ready group in recovery forever.
            member.InCombat || member.IsAttacking || (member.Brain as BotBrain)?.HasAggro == true,
            AutonomousGroupRecoveryState.ResourcesReady(member.HealthPercent, member.ManaPercent,
                member.EndurancePercent, member.MaxMana > 0))).ToArray();

    private static bool MembersFullyRecovered(GameBot[] members) => members.Length >= 2 &&
        members.All(member => AutonomousRestPolicy.IsFullyRecovered(member.HealthPercent,
            member.ManaPercent, member.EndurancePercent, member.MaxMana > 0));

    // Full recovery is still required after a fight. A new pull outside that
    // recovery episode uses the same safe 90/80/80 threshold as regrouping:
    // passive songs, buffs and normal travel can leave a member at 99%, while
    // the puller's hold branch does not start a rest just for that last point.
    /// <summary>Whether a member counts for the party's cohesion and readiness before a new step: in an RvR party a living comrade
    /// waiting at its frontier keep does not (the leader fetches it).</summary>
    public static bool CountsForPull(bool rvr, bool alive, bool waitingAtFrontierKeep) => !(rvr && alive && waitingAtFrontierKeep);

    /// <summary>How many counted members make a party: two, or one when the rest wait at the keep (the leader then goes for them).</summary>
    public static int MinimumPullMembers(int counted, int all) => counted < all ? 1 : 2;

    private static GameBot[] PullMembers(eAutonomousObjectiveKind kind, GameBot[] members) =>
        members.Where(member => CountsForPull(kind == eAutonomousObjectiveKind.RvR, member.IsAlive, member.WaitingAtFrontierKeep)).ToArray();

    private static bool MembersReadyForPull(GameBot[] members, int minimum = 2) => members.Length >= minimum &&
        members.All(member => ReadyForGroupPull(member.HealthPercent, member.ManaPercent,
            member.EndurancePercent, member.MaxMana > 0));

    public static bool ReadyForGroupPull(int health, int power, int endurance, bool usesPower) =>
        AutonomousGroupRecoveryState.ResourcesReady(health, power, endurance, usesPower);

    public static bool ShouldRecoverAfterGroupCombat(bool alreadyRecovering,
        int health, int power, int endurance, bool usesPower) =>
        alreadyRecovering
            ? health < 100 || usesPower && power < 100 || endurance < 100
            : !ReadyForGroupPull(health, power, endurance, usesPower);

    public static Vector3 FormationPoint(GameBot bot, Vector3 center, bool tight)
    {
        Vector3 desired = DesiredFormationPoint(bot, center, tight);
        Zone zone = bot?.CurrentRegion?.GetZone((int)center.X, (int)center.Y);
        return zone != null && PathfindingProvider.Instance.IsAvailable
            ? AutonomousNavigationSurface.MoveAlongGround(PathfindingProvider.Instance,
                  zone, center, desired) ?? center
            : desired;
    }

    private static long MemberKey(GameBot bot) => bot.DatabaseID > 0 ? bot.DatabaseID : bot.ObjectID;

    private static bool TryBuildRendezvousSlots(Session session, GameBot[] members) =>
        TryBuildRendezvousSlots(session, members, out _, out _);

    private static bool TryBuildRendezvousSlots(Session session, GameBot[] members, out string failedMember, out string reason)
    {
        failedMember = string.Empty;
        reason = string.Empty;
        // Owner 2026-12-05: an operator is not assigned a formation slot; it works the engine.
        members = members.Where(member => !AutonomousSiegeJobs.IsSiegeOperator(member)).ToArray();
        Region region = WorldMgr.GetRegion(session.RendezvousRegion);
        Zone zone = region?.GetZone((int)session.Rendezvous.X, (int)session.Rendezvous.Y);
        if (zone == null)
        {
            failedMember = "no zone at the rendezvous";
            reason = "the rendezvous is outside every zone of the region";
            return false;
        }
        bool tight = zone.IsDungeon;
        var resolved = new Dictionary<long, Vector3>();
        foreach (GameBot member in members)
        {
            Vector3 desired = DesiredFormationPoint(member, session.Rendezvous, tight);
            if (!AutonomousRendezvousNavigation.TryResolveFormationSlot(PathfindingProvider.Instance,
                    zone, session.Rendezvous, desired, out Vector3 slot, out string failure))
            {
                failedMember = member.Name;
                reason = $"{failure}; zone={zone.Description} tight={tight} ring={(int)Vector2.Distance(new(desired.X, desired.Y), new(session.Rendezvous.X, session.Rendezvous.Y))}";
                return false;
            }
            resolved[MemberKey(member)] = slot;
        }
        session.RendezvousSlots.Clear();
        foreach ((long key, Vector3 value) in resolved)
            session.RendezvousSlots[key] = value;
        return true;
    }

    public static Vector3 RendezvousFormationPoint(GameBot bot, string groupId, Vector3 center, bool tight)
    {
        if (bot?.Group != null)
        {
            lock (Sync)
            {
                if (TryGetSession(bot.Group, out Session session) && session.Id == groupId &&
                    session.RendezvousSlots.TryGetValue(MemberKey(bot), out Vector3 slot))
                    return slot;
            }
        }
        return FormationPoint(bot, center, tight);
    }

    public static bool IsRendezvousRouteHeld(GameBot bot, string groupId)
    {
        if (bot?.Group == null)
            return false;
        lock (Sync)
        {
            if (!TryGetSession(bot.Group, out Session session) || session.Id != groupId) return false;
            long key = MemberKey(bot);
            if (AtRendezvous(session, bot))
            {
                session.HeldUnreachableMembers.Remove(key);
                session.UnreachableSince.Remove(key);
                session.UnreachableRetried.Remove(key);
                return false;
            }
            if (session.RaidMusterEvent != null && session.ExpeditionRouteRetry.TryGetValue(key, out long retry) &&
                GameLoop.GameLoopTime >= retry)
            {
                session.ExpeditionRouteRetry.Remove(key);
                session.HeldUnreachableMembers.Remove(key);
            }
            else if (session.RaidMusterEvent == null &&
                     session.UnreachableSince.TryGetValue(key, out long firstFailure) &&
                     session.HeldUnreachableMembers.Contains(key) &&
                     GameLoop.GameLoopTime >= firstFailure + UnreachableRouteRetryMilliseconds &&
                     session.UnreachableRetried.Add(key))
            {
                // Release exactly one ordinary retry from the current floor.
                // Keep firstFailure so repeated failures cannot restart the
                // shortened attendance or regroup grace window.
                session.HeldUnreachableMembers.Remove(key);
            }
            return session.HeldUnreachableMembers.Contains(key);
        }
    }

    private static Vector3 DesiredFormationPoint(GameBot bot, Vector3 center, bool tight)
    {
        GameBot[] members = BotMembers(bot?.Group)
            .OrderBy(member => member.DatabaseID > 0 ? member.DatabaseID : member.ObjectID)
            .ToArray();
        int index = Array.IndexOf(members, bot);
        if (index < 0 || members.Length < 2)
        {
            AutonomousFormation.Offset fallback = AutonomousFormation.For(bot?.Name, tight);
            double fallbackRadians = fallback.AngleDegrees * Math.PI / 180d;
            return new(center.X + (float)(Math.Cos(fallbackRadians) * fallback.Distance),
                center.Y + (float)(Math.Sin(fallbackRadians) * fallback.Distance), center.Z);
        }

        // An even ring gives every 2-8 member group a distinct deterministic
        // slot. It avoids hash collisions and remains stable across AI turns,
        // so waiting members do not stand in a stack or continuously reshuffle.
        int radius = tight ? 48 + members.Length * 2 : 64 + members.Length * 3;
        double angle = (Math.PI * 2d * index / members.Length) +
                       (RuntimeHelpers.GetHashCode(bot.Group) & 31) * (Math.PI / 180d);
        return new(center.X + (float)(Math.Cos(angle) * radius),
            center.Y + (float)(Math.Sin(angle) * radius), center.Z);
    }

    /// <summary>Stops reissuing an impossible route. One distinct coordinator
    /// reselection and one bounded retry are allowed; only a repeat failure
    /// shortens that member's ordinary fifteen-minute attendance window.</summary>
    public static bool ReportUnreachableRendezvous(GameBot bot, string groupId, string reason)
    {
        if (bot?.Group == null || string.IsNullOrWhiteSpace(groupId))
            return false;
        lock (Sync)
        {
            Group group = bot.Group;
            if (!Sessions.TryGetValue(group, out Session session) || session.Id != groupId ||
                !IsAssemblyPhase(session.Phase) && session.Phase != "Regrouping")
                return false;

            if (session.RaidMusterEvent != null)
            {
                // Never relocate an event party to an unrelated town while
                // its expedition is counting attendance at a fixed service hub.
                long memberKey = MemberKey(bot);
                // 2026-10-16: Midgard raid parties gathering at Vindsaul Faste's Gothi of the Aesir kept a member on the
                // one-cell walled-off patch at 704633,738032 (navmesh/pockets.json); every route from it failed and the
                // member was dropped from the raid. A member standing in a listed pocket is put on the nearest real
                // ground instead and retries at once.
                if (bot.CurrentZone is Zone pocketZone && AutonomousZonePockets.Contains(pocketZone.ID, bot.X, bot.Y, bot.Z) &&
                    AutonomousNavigationSurface.TryNearestWalkableFloor(PathfindingProvider.Instance, pocketZone,
                        new System.Numerics.Vector3(bot.X, bot.Y, bot.Z), 1_500, out System.Numerics.Vector3 ground, leavePocket: true) &&
                    bot.MoveInRegion(bot.CurrentRegionID, (int)ground.X, (int)ground.Y, (int)ground.Z, bot.Heading, true))
                {
                    session.ExpeditionRouteRetry.Remove(memberKey);
                    Log.Warn($"REALM_RAID_HUB_POCKET_ESCAPE event={session.RaidMusterEvent} group={session.Id} bot={bot.Name} " +
                             $"region={bot.CurrentRegionID} to={(int)ground.X},{(int)ground.Y},{(int)ground.Z}");
                    return true;
                }
                if (session.HeldUnreachableMembers.Add(memberKey))
                    Log.Warn($"REALM_RAID_HUB_ROUTE_FAILED event={session.RaidMusterEvent} group={session.Id} bot={bot.Name} region={bot.CurrentRegionID} position={bot.X},{bot.Y},{bot.Z} reason={reason}");
                int failures = session.ExpeditionRouteFailures[memberKey] = session.ExpeditionRouteFailures.GetValueOrDefault(memberKey) + 1;
                // A member stranded on a disconnected patch of navmesh retried the same
                // route every minute forever (Yrdis, Tuscaran rally, 2026-10-04: 59 times
                // in 80 minutes) and its party never counted at the hub. After a few
                // failed attempts it leaves the party (no teleport) and the other
                // members go on; the raid recruits normally around the gap.
                if (RealmRaidHubEscape.ShouldEscape(failures))
                {
                    session.ExpeditionRouteFailures.Remove(memberKey);
                    session.ExpeditionRouteRetry.Remove(memberKey);
                    session.HeldUnreachableMembers.Remove(memberKey);
                    if (session.PveRoles.Remove(memberKey, out BotPveGroupRole lostRole))
                        session.ReleasedRaidRoles.Add(lostRole);
                    AutonomousRealmRaid.ReleasePartyMember(group, bot);
                    session.ProcessingAttendanceRemovals = true;
                    try
                    {
                        group.RemoveMember(bot, retainSingleRemainingMember: true);
                        AutonomousObjectiveAssignments.BeginSoloAfterGroupTask(bot, "Released from the raid party: no connected route to the hub");
                    }
                    finally { session.ProcessingAttendanceRemovals = false; }
                    session.LockedSize = BotMembers(group).Length;
                    Log.Warn($"REALM_RAID_HUB_ROUTE_RELEASED event={session.RaidMusterEvent} group={session.Id} bot={bot.Name} region={bot.CurrentRegionID} position={bot.X},{bot.Y},{bot.Z} failures={failures}");
                    return true;
                }
                session.ExpeditionRouteRetry[memberKey] = GameLoop.GameLoopTime + 60_000;
                return true;
            }
            // Owner 2026-11-02: "una volta impostato il punto di raduno, i membri che hanno problemi del tipo 'non trovo la
            // strada' vengono teletrasportati al punto di raduno dal sistema". The rendezvous never moves again: moving it to
            // the reporter's own ground dragged whole parties back over the keeper - albion-d73f04-028 crossed to Emain at
            // 20:36:35 and was ordered home three seconds later, and albion-d73f04-023 bounced Odin/Home four times. The
            // stuck member is put on the rendezvous instead, once, and walks on with the rest.
            if (session.TeleportedToRendezvous.Add(MemberKey(bot)))
            {
                Vector3 rally = session.Rendezvous;
                ushort rallyRegion = session.RendezvousRegion;
                if (bot.MoveTo(new GameLocation($"{session.RendezvousName} rally", rallyRegion,
                        (int)rally.X, (int)rally.Y, (int)rally.Z)))
                {
                    session.HeldUnreachableMembers.Remove(MemberKey(bot));
                    session.UnreachableSince.Remove(MemberKey(bot));
                    session.UnreachableRetried.Remove(MemberKey(bot));
                    session.Attendance.Reset();
                    Log.Info($"RVR_MEMBER_TELEPORTED_TO_RENDEZVOUS group={session.Id} bot=\"{bot.Name}\" " +
                             $"to={(int)rally.X},{(int)rally.Y},{(int)rally.Z} region={rallyRegion} " +
                             $"town=\"{session.RendezvousName}\" reason=\"{reason}\"");
                    return true;
                }
                // The move did not take: let this member ask again rather than leave it stuck with no second chance.
                session.TeleportedToRendezvous.Remove(MemberKey(bot));
            }

            long key = MemberKey(bot);
            if (!session.HeldUnreachableMembers.Add(key))
                return true;
            long now = GameLoop.GameLoopTime;
            session.UnreachableSince.TryAdd(key, now);
            // Owner 2026-11-02: "ok ma deve essere espulso dal gruppo". Being left out of the count was not enough: after
            // the grace the member leaves the party, so the roster, the leader election and the leash only ever see the
            // people who are actually there. The leader is never expelled - it is the anchor the rest read.
            if (ExpelsUnreachableMember(session.ObjectiveKind, bot == session.Leader,
                    now - session.UnreachableSince[key]))
            {
                long waited = now - session.UnreachableSince[key];
                session.HeldUnreachableMembers.Remove(key);
                session.UnreachableSince.Remove(key);
                session.UnreachableRetried.Remove(key);
                Log.Warn($"RVR_GROUP_EXPELS_UNREACHABLE_MEMBER group={session.Id} bot=\"{bot.Name}\" id={bot.DatabaseID} " +
                         $"region={bot.CurrentRegionID} waited={waited}ms reason=\"{reason}\"");
                bot.Group?.RemoveMember(bot);
                return true;
            }
            if (session.UnreachableRetried.Contains(key))
            {
                if (session.Phase == "Meeting up")
                    session.Attendance.LimitDeadline(key, now, UnreachableRouteGraceMilliseconds);
                else if (session.Phase == "Leader staging" && bot == session.Leader &&
                         session.LeaderStagingDeadlineTick > 0)
                {
                    long limited = Math.Min(session.LeaderStagingDeadlineTick,
                        now + UnreachableRouteGraceMilliseconds);
                    if (limited < session.LeaderStagingDeadlineTick)
                    {
                        session.LeaderStagingDeadlineTick = limited;
                        session.LeaderStagingDeadlineUtc = DateTime.UtcNow.AddMilliseconds(limited - now);
                    }
                }
            }
            if (DiagnosticLog.Allow($"unreachable-rendezvous:{session.Id}:{bot.DatabaseID}", GameLoop.GameLoopTime, GroupDiagnosticWindowMilliseconds, out int suppressed))
                Log.Info($"AUTONOMOUS_GROUP_UNREACHABLE_RENDEZVOUS group={session.Id} bot=\"{bot.Name}\" " +
                         $"id={bot.DatabaseID} region={bot.CurrentRegionID} position={bot.X},{bot.Y},{bot.Z} " +
                         $"rendezvous={session.RendezvousRegion}:{(int)session.Rendezvous.X},{(int)session.Rendezvous.Y},{(int)session.Rendezvous.Z} " +
                         // 2026-11-19: the slot the member is sent to (none: the formation point around the rendezvous), to tell a slot of an earlier
                         // meeting from one of this regroup.
                         $"slot={(session.RendezvousSlots.TryGetValue(key, out Vector3 reportedSlot) ? $"{(int)reportedSlot.X},{(int)reportedSlot.Y},{(int)reportedSlot.Z} slotFromRendezvous={(int)Vector3.Distance(reportedSlot, session.Rendezvous)}" : "none")} " +
                         $"phase=\"{session.Phase}\" disbanding={session.Disbanding} " +
                         $"reason=\"{reason}\"" + LogRateLimiter.SuppressedSuffix(suppressed));
            return true;
        }
    }

    public static bool IsMaterialRendezvousChange(ushort previousRegion, Vector3 previous,
        ushort candidateRegion, Vector3 candidate) =>
        previousRegion != candidateRegion ||
        Vector2.DistanceSquared(new(previous.X, previous.Y), new(candidate.X, candidate.Y)) >= 128 * 128 ||
        MathF.Abs(previous.Z - candidate.Z) >= 160;

    public static void OnMemberRemoved(Group group, GameLiving living)
    {
        if (living is not GameBot bot || !bot.IsAutonomousWorldBot || bot.IsTemporaryGroupHelper)
            return;
        lock (Sync)
        {
            ClearMetadata(bot, true);
            if (group != null && Sessions.TryGetValue(group, out Session session))
            {
                if (!session.ProcessingAttendanceRemovals && !session.Ending &&
                    session.ObjectiveKind == eAutonomousObjectiveKind.GroupPve)
                {
                    FinishGroupTask(session, $"{bot.Name} left the locked PvE party");
                    return;
                }
                if (!session.ProcessingAttendanceRemovals && BotMembers(group).Length < 2)
                    FinishGroupTask(session, "A member left and fewer than two active bots remain");
                else if (!session.ProcessingAttendanceRemovals)
                {
                    GameBot[] remaining = BotMembers(group);
                    GameBot previousLeader = session.Leader;
                    GameBot replacement = ChooseLeader(session, remaining);
                    if (previousLeader == bot && replacement != null && IsAssemblyPhase(session.Phase))
                    {
                        // The old meetup was anchored to a leader who no longer
                        // belongs to the party. Elect an actual member and give
                        // that member a fresh, reachable staging contract.
                        if (!TryChooseRendezvous(replacement, session.ObjectiveKind, out Vector3 point,
                                out string name, out ushort region))
                        {
                            FinishGroupTask(session, "The group leader left and no replacement rendezvous is reachable");
                        }
                        else
                        {
                            session.Rendezvous = point;
                            session.RendezvousName = name;
                            session.RendezvousRegion = region;
                            session.Phase = "Leader staging";
                            session.LeaderReadyForAssembly = false;
                            session.LockedSize = remaining.Length;
                            session.Camp = null;
                            session.Attendance.Reset();
                            session.LeaderStagingDeadlineTick = GameLoop.GameLoopTime + LeaderStagingTimeoutMilliseconds;
                            session.LeaderStagingDeadlineUtc = DateTime.UtcNow.AddMilliseconds(LeaderStagingTimeoutMilliseconds);
                            if (TryBuildRendezvousSlots(session, remaining))
                                WriteSessionMetadata(session, remaining);
                            else
                                FinishGroupTask(session, "The replacement leader has no valid formation staging point");
                        }
                    }
                    else if (Sessions.ContainsKey(group))
                    {
                        // Publish replacement leader/puller membership now;
                        // do not leave the launcher stale until another member's
                        // low-frequency AI pulse happens to run.
                        session.LockedSize = remaining.Length;
                        WriteSessionMetadata(session, remaining);
                    }
                }
                AutonomousObjectiveAssignments.BeginSoloAfterGroupTask(bot,
                    "Left autonomous party; choosing independent work");
            }
        }
    }


    public static void OnDisbanding(Group group)
    {
        if (group == null)
            return;
        AutonomousDefensivePull.Cancel(group);
        lock (Sync)
        {
            AutonomousRealmRaid.RemoveParty(group);
            string lostRaid = RaidRoster.RaidOf(group);
            if (lostRaid != null && RaidRoster.Drop(group))
                Log.Info($"RAID_GROUP_LOST raid={lostRaid} group={(Sessions.TryGetValue(group, out Session lost) ? lost.Id : "?")} reason=\"disbanded\"");
            if (Sessions.TryGetValue(group, out Session ending) && ending.ObjectiveKind == eAutonomousObjectiveKind.RvR)
                AutonomousRvrEventLayer.RemoveForce(ending.Id);
            foreach (GameBot bot in AllBotMembers(group))
                ClearMetadata(bot, true);
            Sessions.Remove(group);
        }
    }

    /// <summary>
    /// What limits PvE party formation, tallied per 15-second pass and logged every ten minutes (diagnostics only; the counters
    /// are touched from the maintenance pass alone and are approximate). 2026-10-28: 974 bots timed out waiting 20 minutes
    /// and 121 parties formed in three hours, while a role simulation on the live population said about two thirds could
    /// be grouped; the pass excludes every bot in combat, so grinding solo while waiting may be what keeps a party of five
    /// from being available at once.
    /// </summary>
    private static class FormationStats
    {
        private const long WindowMilliseconds = 10 * 60_000;
        private static long _nextFlushTick;
        public static long Passes, SlotCapped, Waiting, BusyCombat, BusyOther, Available, LeadersTried, PoolSum,
            RosterFailed, SmallPool, Formed, NoRendezvous;

        public static void Observe(GameBot[] activeRoster, GameBot[] available)
        {
            foreach (GameBot bot in activeRoster)
            {
                if (!bot.IsAlive || bot.IsTemporaryGroupHelper || bot.Group != null) continue;
                Waiting++;
                if (bot.InCombat || bot.IsAttacking || (bot.Brain as BotBrain)?.HasAggro == true) BusyCombat++;
                else if (bot.IsOnStableMasterRoute || bot.IsReturningAfterRelease) BusyOther++;
            }
            Available += available.Length;
        }

        public static void FlushIfDue()
        {
            long now = GameLoop.GameLoopTime;
            if (_nextFlushTick == 0) _nextFlushTick = now + WindowMilliseconds;
            if (now < _nextFlushTick) return;
            _nextFlushTick = now + WindowMilliseconds;
            long passes = Math.Max(1, Passes - SlotCapped);
            Log.Info($"AUTONOMOUS_GROUP_FORMATION_STATS windowMinutes=10 passes={Passes} slotCapped={SlotCapped} " +
                     $"avgWaiting={Waiting / passes} avgBusyCombat={BusyCombat / passes} avgBusyOther={BusyOther / passes} " +
                     $"avgAvailable={Available / passes} leadersTried={LeadersTried} avgPool={(LeadersTried == 0 ? 0 : PoolSum / LeadersTried)} " +
                     $"rosterFailed={RosterFailed} smallPool={SmallPool} formed={Formed} noRendezvous={NoRendezvous}");
            Passes = SlotCapped = Waiting = BusyCombat = BusyOther = Available = LeadersTried = PoolSum =
                RosterFailed = SmallPool = Formed = NoRendezvous = 0;
        }
    }

    private static void TryFormGroups()
    {
        TryFormGroups(eAutonomousObjectiveKind.GroupPve);
        TryFormGroups(eAutonomousObjectiveKind.RvR);
    }

    /// <summary>
    /// Owner 2026-10-31: no RvR group forms in the first minutes after the server starts (the PvE groups are not delayed), so that the
    /// bots enter the world, highest level first, before anybody groups.
    /// Owner 2026-11-01: five minutes, not ten - the entrance is quick enough and ten minutes of an empty frontier is wasted play.
    /// </summary>
    public static readonly TimeSpan FormationDelayAfterStart = TimeSpan.FromMinutes(5);

    private static readonly DateTime ServerStartedUtc = ServerStart();

    private static DateTime ServerStart()
    {
        try { return System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime(); }
        catch (Exception) { return DateTime.UtcNow; }
    }

    public static bool FormationDelayElapsed(TimeSpan sinceStart) => sinceStart >= FormationDelayAfterStart;

    /// <summary>The start delay holds the RvR groups only.</summary>
    public static bool FormationBlocked(eAutonomousObjectiveKind objectiveKind, TimeSpan sinceStart) =>
        objectiveKind == eAutonomousObjectiveKind.RvR && !FormationDelayElapsed(sinceStart);

    private static void TryFormGroups(eAutonomousObjectiveKind objectiveKind)
    {
        if (FormationBlocked(objectiveKind, DateTime.UtcNow - ServerStartedUtc))
            return;
        ref long nextFormationTick = ref objectiveKind == eAutonomousObjectiveKind.RvR
            ? ref _nextRvrFormationTick
            : ref _nextGroupPveFormationTick;
        if (GameLoop.GameLoopTime < nextFormationTick)
            return;
        nextFormationTick = GameLoop.GameLoopTime + 15_000;
        bool pve = objectiveKind == eAutonomousObjectiveKind.GroupPve;
        if (pve)
        {
            FormationStats.FlushIfDue();
            FormationStats.Passes++;
        }

        // One existing low-frequency pass expires whole groups, including a
        // warband whose own members are currently all on horses or in combat.
        foreach (Session expired in Sessions.Values.Where(session => session.ObjectiveKind == objectiveKind &&
                     session.TaskClock.HasExpired(GameLoop.GameLoopTime) &&
                     AutonomousRealmRaid.GetView(session.Group) == null &&
                     // Owner 2026-12-07: a group held by a raid has no task deadline until the raid releases it.
                     !RaidRoster.IsReserved(session.Group) &&
                     !(session.ObjectiveKind == eAutonomousObjectiveKind.RvR &&
                       AutonomousRvrEventLayer.IsForceCommitted(session.Id, GameLoop.GameLoopTime))).ToArray())
        {
            if (AutonomousRealmRaid.TryConsumeRelease(expired.Group, out string releaseReason))
                FinishGroupTask(expired, releaseReason);
            else if (expired.ObjectiveKind != eAutonomousObjectiveKind.RvR)
                FinishGroupTask(expired, "Shared group task expired");
            // Owner 2026-11-14: an RvR group whose time is up goes to the nearest border keep and dissolves there (UpdateDisbanding).
            else if (!expired.Disbanding)
                BeginDisbanding(expired, BotMembers(expired.Group));
        }

        GameBot[] snapshot = AutonomousBotRegistry.Snapshot();
        GameBot[] activeRoster = snapshot
            .Where(bot => !bot.IsTemporaryGroupHelper && AutonomousObjectiveAssignments.Is(bot, objectiveKind))
            .ToArray();
        // Owner 2026-12-01: free BG-eligible bots wait for the battleground allocator instead of
        // entering a PvE party while their realm/band still has a free slot. RvR is untouched.
        IReadOnlyDictionary<(eRealm Realm, int Band), int> battlegroundCounts = null;
        if (pve)
        {
            var counts = new Dictionary<(eRealm, int), int>();
            foreach (GameBot bot in snapshot)
                if (AutonomousObjectiveAssignments.Is(bot, eAutonomousObjectiveKind.Battleground))
                {
                    (eRealm, int) key = (bot.Realm, BotGoalSettings.BandForLevel(bot.Level));
                    counts[key] = counts.GetValueOrDefault(key) + 1;
                }
            battlegroundCounts = counts;
        }
        int groupedCount = activeRoster.Count(bot => bot.Group != null);
        // Allocation has already capped the GroupPve cohort at its population
        // target. Applying the legacy 40% cap again here would reduce it to 16%
        // of the full roster.
        int maximumGrouped = MaximumGroupedForObjective(objectiveKind, activeRoster.Length);
        int availableGroupSlots = maximumGrouped - groupedCount;
        if (objectiveKind != eAutonomousObjectiveKind.RvR && availableGroupSlots < 2)
        {
            if (pve) FormationStats.SlotCapped++;
            return;
        }
        Dictionary<eRealm, int> initiallyGroupedByRealm = activeRoster
            .Where(bot => bot.Group != null)
            .GroupBy(bot => bot.Realm)
            .ToDictionary(group => group.Key, group => group.Count());

        GameBot[] available = activeRoster
            .Where(bot => bot.IsAlive && !bot.IsTemporaryGroupHelper && !bot.IsPlayerLedGroup && bot.Group == null && bot.CurrentRegion != null &&
                          !AutonomousRealmRaid.IsReserved(bot) &&
                          (objectiveKind != eAutonomousObjectiveKind.GroupPve ||
                           !AutonomousObjectiveAssignments.ShouldHoldFreeBotForAllocator(bot, battlegroundCounts)) &&
                          (objectiveKind != eAutonomousObjectiveKind.GroupPve ||
                           AutonomousBotGoalPolicy.GroupsAllowed(bot.Level) &&
                           CanRecruitPveMember(bot.IsOnStableMasterRoute, bot.IsReturningAfterRelease,
                               bot.InCombat, bot.IsAttacking, (bot.Brain as BotBrain)?.HasAggro == true, 0)) &&
                          AutonomousObjectiveAssignments.Is(bot, objectiveKind))
            .OrderBy(_ => Random.Shared.Next())
            .ToArray();
        if (pve) FormationStats.Observe(activeRoster, available);
        if (objectiveKind == eAutonomousObjectiveKind.RvR)
        {
            long waitNow = GameLoop.GameLoopTime;
            var waiting = new HashSet<long>(available.Select(bot => bot.DatabaseID));
            foreach (GameBot bot in available)
                RvrWaitingSince.TryAdd(bot.DatabaseID, waitNow);
            foreach (long id in RvrWaitingSince.Keys.ToArray())
                if (!waiting.Contains(id))
                    RvrWaitingSince.TryRemove(id, out _);
        }
        var claimed = new HashSet<GameBot>();
        int rendezvousChecks = 0;
        // RvR stages at the realm's fixed border keep, so the leader is the
        // bot closest to it. PvE meets around its leader and keeps the
        // shuffled draw below.
        IEnumerable<GameBot> leaders = available;
        if (objectiveKind == eAutonomousObjectiveKind.RvR)
        {
            var crossings = new Dictionary<(eRealm Realm, ushort Region), DbZonePoint>();
            // A class that goes alone does not lead a group (AutonomousRvrFormation.IsSoloStealth).
            leaders = AutonomousRvrStaging.ClosestToStagingFirst(available.Where(bot => !AutonomousRvrFormation.IsSoloStealth(
                (eCharacterClass)bot.CharacterClass.ID)).ToArray(), bot => bot.Realm, bot =>
                AutonomousRvrStaging.TryGetNearestBorderKeep(bot, out AutonomousRvrStaging.BorderKeep keep, crossings)
                    ? AutonomousWorldBotController.EstimateTravelMinutes(bot, keep.RegionId,
                        (int)keep.Position.X, (int)keep.Position.Y, crossings)
                    : double.MaxValue);
        }

        foreach (GameBot leader in leaders)
        {
            // Bad geometry must not turn one formation pass into thousands of
            // native queries. Continue with more candidates on the next pass.
            // (Raised from 4 checks / 35% leader draw: only 248 groups formed in
            // an eight-hour run while 3,640 bots timed out waiting.)
            if (rendezvousChecks >= 6) break;
            if (claimed.Contains(leader) ||
                objectiveKind != eAutonomousObjectiveKind.RvR && Random.Shared.NextDouble() >= 0.6)
                continue;
            // RvR reserves are realm-local: Albion grouping cannot consume the
            // independent Midgard/Hibernia roamer reserve, and vice versa.
            int leaderSlots = objectiveKind == eAutonomousObjectiveKind.RvR
                ? AvailableGroupSlotsForObjective(objectiveKind,
                    activeRoster.Count(candidate => candidate.Realm == leader.Realm),
                    initiallyGroupedByRealm.GetValueOrDefault(leader.Realm))
                : availableGroupSlots - claimed.Count;
            int largestAllowed = Math.Min(8, leaderSlots - (objectiveKind == eAutonomousObjectiveKind.RvR
                ? claimed.Count(candidate => candidate.Realm == leader.Realm)
                : 0));
            // PvE prefers a full eight, but a region short on healers or tanks
            // may start a smaller viable party (see PveRosterTemplates).
            int minimumRequired = objectiveKind == eAutonomousObjectiveKind.GroupPve ? MinimumPveFormationSize : 2;
            if (largestAllowed < minimumRequired)
            {
                // One realm's full reserve must not prevent a later realm from
                // creating its own compatible RvR roaming party.
                if (ShouldContinueFormationSearch(objectiveKind, largestAllowed))
                    continue;
                break;
            }
            // A one means this actor remains an independent roamer; two
            // through eight create an actual warband. The realm-local reserve
            // below still guarantees that grouping pressure cannot consume
            // every solo RvR character.
            int rolledSize = 8;
            long leaderQueueWait = objectiveKind == eAutonomousObjectiveKind.GroupPve ? PveQueueWaitMilliseconds(leader) : 0;
            GameBot[] compatiblePool = available
                .Where(candidate => candidate != leader && !claimed.Contains(candidate) && candidate.Group == null &&
                                     AutonomousObjectiveAssignments.Is(candidate, objectiveKind) &&
                                     // Owner 2026-10-31: an RvR group is made of every candidate of the realm, wherever it is; the members
                                     // walk (or ride, or port) to the meeting point, the realm's border keep. PvE keeps the leader's region.
                                     candidate.Realm == leader.Realm &&
                                     (objectiveKind == eAutonomousObjectiveKind.RvR || candidate.CurrentRegionID == leader.CurrentRegionID) &&
                                     LevelsCompatible(leader.Level, candidate.Level) &&
                                     (objectiveKind != eAutonomousObjectiveKind.GroupPve ||
                                      CanRecruitPveMember(candidate.IsOnStableMasterRoute,
                                          candidate.IsReturningAfterRelease, candidate.InCombat,
                                          candidate.IsAttacking, (candidate.Brain as BotBrain)?.HasAggro == true,
                                          candidate.GetDistanceTo(leader),
                                          PveRecruitmentDistance(Math.Max(leaderQueueWait, PveQueueWaitMilliseconds(candidate))))))
                .OrderBy(candidate => Math.Abs(candidate.Level - leader.Level))
                .ThenBy(candidate => candidate.GetDistanceTo(leader))
                .ToArray();
            Dictionary<long, BotPveGroupRole> pveRoles = null;
            GameBot[] compatible;
            if (objectiveKind == eAutonomousObjectiveKind.GroupPve)
            {
                FormationStats.LeadersTried++;
                FormationStats.PoolSum += compatiblePool.Length;
                if (!TryBuildPveRoster(leader, compatiblePool, out compatible, out pveRoles,
                        MinimumPveFormationSize, largestAllowed))
                {
                    FormationStats.RosterFailed++;
                    if (compatiblePool.Length < MinimumPveFormationSize - 1) FormationStats.SmallPool++;
                    continue;
                }
                rolledSize = compatible.Length + 1;
            }
            else
            {
                if (objectiveKind == eAutonomousObjectiveKind.RvR)
                {
                    // Owner 2026-10-31: groups of eight (seven after forty-five minutes of waiting), the classes that go alone only
                    // as attackers, to fill what the others leave (AutonomousRvrFormation).
                    long waitedNow = GameLoop.GameLoopTime;
                    long longestWait = Math.Max(waitedNow - RvrWaitingSince.GetValueOrDefault(leader.DatabaseID, waitedNow),
                        compatiblePool.Length == 0 ? 0 : compatiblePool.Max(candidate =>
                            waitedNow - RvrWaitingSince.GetValueOrDefault(candidate.DatabaseID, waitedNow)));
                    int target = AutonomousRvrFormation.TargetSize(1 + compatiblePool.Length, longestWait);
                    if (target == 0)
                        continue;
                    rolledSize = target;
                    int fromPool = Math.Min(target - 1, compatiblePool.Length);
                    // Owner 2026-10-28: one speed song, two who heal, one who mezzes or roots and one tank when they can be had;
                    // a party with a place uncovered is still formed (AutonomousRvrRoster). Owner 2026-11-22: a stealth class
                    // (the Minstrel excluded) can fill one attacker place, last and only when no other member can fill it; the
                    // Select takes at most one.
                    var poolRoles = compatiblePool.Select(AutonomousRvrRoster.RolesOf).ToArray();
                    var picked = AutonomousRvrRoster.Select(AutonomousRvrRoster.RolesOf(leader), poolRoles, fromPool, leader.Realm)
                        .Select(index => compatiblePool[index]).ToList();
                    compatible = picked.ToArray();
                }
                else
                    compatible = compatiblePool.Take(rolledSize - 1).ToArray();
            }

            // Owner 2026-11-02: "aggiungi una regola per la formazione dei gruppi mid, 1 solo bonedancer per gruppo" and
            // "sostituisci il bd con un altro membro disponibile". The leader counts, so a Bonedancer leader leaves no
            // place for a second one, and the empty place is filled from the same pool rather than left vacant.
            if (leader.Realm == eRealm.Midgard)
                compatible = AtMostOneBonedancer(leader, compatible, compatiblePool, rolledSize - 1);

            // Owner 2026-11-09: an RvR group has a minimum size. Owner 2026-11-23: it is at least seven members and is formed only with the roles the
            // owner requires: one speed, 1-2 healers, 1 controller (2 in Midgard) and 2-4 attackers and tanks together (2-3 in
            // Midgard). The one-Bonedancer rule can leave a Midgard group with two or three, and such a group is not formed.
            if (objectiveKind == eAutonomousObjectiveKind.RvR)
            {
                if (AutonomousRvrFormation.BelowMinimum(compatible.Length + 1))
                    continue;
                AutonomousRvrRoster.Role[] finalRoles = compatible.Select(AutonomousRvrRoster.RolesOf)
                    .Append(AutonomousRvrRoster.RolesOf(leader)).ToArray();
                if (!AutonomousRvrRoster.HasRequiredRoles(finalRoles, leader.Realm))
                    continue;
                if (Log.IsInfoEnabled && compatible.Length >= 3)
                    Log.Info($"AUTONOMOUS_RVR_ROSTER realm={GlobalConstants.RealmToName(leader.Realm)} size={compatible.Length + 1} " +
                             AutonomousRvrRoster.Summary(finalRoles));
            }

            static GameBot[] AtMostOneBonedancer(GameBot leader, GameBot[] candidates, GameBot[] pool, int wanted)
            {
                bool taken = IsBonedancer(leader);
                var kept = new List<GameBot>(Math.Max(wanted, candidates.Length));
                void Take(GameBot candidate)
                {
                    if (IsBonedancer(candidate))
                    {
                        if (taken)
                            return;
                        taken = true;
                    }
                    kept.Add(candidate);
                }

                foreach (GameBot candidate in candidates)
                    Take(candidate);
                foreach (GameBot candidate in pool)
                {
                    if (kept.Count >= wanted)
                        break;
                    if (candidate != leader && !kept.Contains(candidate))
                        Take(candidate);
                }
                return kept.ToArray();
            }

            static bool IsBonedancer(GameBot bot) =>
                bot?.CharacterClass != null && (eCharacterClass)bot.CharacterClass.ID == eCharacterClass.Bonedancer;

            var group = new Group(leader);
            GroupMgr.AddGroup(group);
            if (!group.AddMember(leader))
            {
                GroupMgr.RemoveGroup(group);
                continue;
            }
            claimed.Add(leader);
            foreach (GameBot candidate in compatible)
            {
                if (group.AddMember(candidate))
                    claimed.Add(candidate);
            }
            if (group.MemberCount < 2)
            {
                group.DisbandGroup();
                continue;
            }

            rendezvousChecks++;
            long sessionStart = SlowSerialWork.Start();
            Session session = NewSession(group, leader, rolledSize, objectiveKind);
            if (SlowSerialWork.IsSlow(sessionStart))
                SlowSerialWork.Lap($"group meetup realm={GlobalConstants.RealmToName(leader.Realm)} objective={objectiveKind} " +
                                   $"leader={leader.Name} at={leader.CurrentRegionID}:{leader.X},{leader.Y},{leader.Z} size={rolledSize} " +
                                   (session == null ? "meetup=none" : $"meetup={session.RendezvousName} {session.RendezvousRegion}:" +
                                       $"{(int)session.Rendezvous.X},{(int)session.Rendezvous.Y},{(int)session.Rendezvous.Z}"), sessionStart);
            if (session == null)
            {
                GameBot[] unmatched = BotMembers(group);
                group.DisbandGroup();
                if (pve) FormationStats.NoRendezvous++;
                foreach (GameBot member in unmatched)
                    AutonomousObjectiveAssignments.BeginSoloAfterGroupTask(member, "No connected rendezvous is available");
                continue;
            }
            if (pveRoles != null)
                foreach ((long key, BotPveGroupRole role) in pveRoles)
                    session.PveRoles[key] = role;
            if (objectiveKind == eAutonomousObjectiveKind.GroupPve)
                session.Puller = ChooseLockedPvePuller(session, BotMembers(group));
            Sessions[group] = session;
            GameBot[] formedMembers = BotMembers(group);
            WriteSessionMetadata(session, formedMembers);
            if (pve) FormationStats.Formed++;
            Log.Info($"AUTONOMOUS_GROUP_FORMED group={session.Id} realm={GlobalConstants.RealmToName(leader.Realm)} " +
                     $"size={formedMembers.Length} lockedSize={session.LockedSize} objective={objectiveKind} " +
                     $"members=\"{string.Join(",", formedMembers.Select(member => member.Name))}\" " +
                     $"rendezvous={session.RendezvousRegion}:{(int)session.Rendezvous.X},{(int)session.Rendezvous.Y},{(int)session.Rendezvous.Z}");
            // Owner 2026-11-04: a party of eight gamebots with no guild joins one together (AutonomousGuildFounding).
            if (formedMembers.Length == AutonomousGuildFounding.PartySize)
                AutonomousGuildFounding.OnPartyFormed(formedMembers);
            if (claimed.Count >= 15)
                break;
        }
    }

    private static Session NewSession(Group group, GameBot leader, int lockedSize = 0, eAutonomousObjectiveKind objectiveKind = eAutonomousObjectiveKind.GroupPve, SharedCamp raidStaging = null) =>
        NewSession(group, leader, lockedSize, objectiveKind, raidStaging, out _);

    private static Session NewSession(Group group, GameBot leader, int lockedSize, eAutonomousObjectiveKind objectiveKind,
        SharedCamp raidStaging, out string failure)
    {
        failure = null;
        Vector3 center;
        string rendezvousName;
        ushort rendezvousRegion;
        if (raidStaging != null)
        {
            center = new(raidStaging.X, raidStaging.Y, raidStaging.Z);
            rendezvousName = raidStaging.ZoneName + " raid staging";
            rendezvousRegion = raidStaging.RegionId;
        }
        else if (!TryChooseRendezvous(leader, objectiveKind, out center, out rendezvousName, out rendezvousRegion, out failure))
            return null;
        var session = new Session
        {
            Group = group,
            Leader = leader,
            Id = SessionId(leader.Realm, ++_nextGroupNumber),
            Rendezvous = center,
            RendezvousName = rendezvousName,
            TaskClock = new AutonomousGroupTaskClock(objectiveKind),
            // Owner 2026-10-31: an RvR group has twenty minutes to gather at its meeting point (fifteen for the others).
            Attendance = new AutonomousRendezvousAttendance(objectiveKind == eAutonomousObjectiveKind.RvR
                ? AutonomousRendezvousAttendance.RvrTimeoutMilliseconds : AutonomousRendezvousAttendance.TimeoutMilliseconds),
            LockedSize = lockedSize > 0 ? lockedSize : BotMembers(group).Length,
            PreferredLevelBonus = RollPreferredLevelBonus(lockedSize > 0 ? lockedSize : BotMembers(group).Length),
            ObjectiveKind = objectiveKind,
            RendezvousRegion = rendezvousRegion,
            LeaderStagingDeadlineTick = GameLoop.GameLoopTime + LeaderStagingTimeoutMilliseconds,
            LeaderStagingDeadlineUtc = DateTime.UtcNow.AddMilliseconds(LeaderStagingTimeoutMilliseconds),
        };
        if (!TryBuildRendezvousSlots(session, BotMembers(group), out string failedMember, out string slotFailure))
        {
            failure = failedMember.Length > 0 ? $"{failedMember}: {slotFailure}" : slotFailure;
            return null;
        }
        if (objectiveKind == eAutonomousObjectiveKind.GroupPve && session.PveRoles.Count == 0)
        {
            GameBot[] exact = BotMembers(group);
            if (!(raidStaging != null ? TryAssignExpeditionRoles(exact, leader, out Dictionary<long, BotPveGroupRole> roles) :
                TryAssignExactPveRoles(exact, leader, out roles)))
                return null;
            foreach ((long key, BotPveGroupRole role) in roles)
                session.PveRoles[key] = role;
            session.Puller = ChooseLockedPvePuller(session, exact);
        }
        session.Recovery.Observe(RecoveryMembers(session, BotMembers(group), false), false);
        if (raidStaging != null)
        {
            session.Phase = "Meeting up";
            session.LeaderReadyForAssembly = true;
        }
        return session;
    }

    private static bool UpdateSession(Session session, GameBot[] members)
    {
        // Owner 2026-11-14: a member that died or waits at its keep after a release is not watched by the stall check, so its clock
        // would stay at the old reading and a member back from the keep read as stalled for the whole time (3,069 s, 2,456 s).
        foreach (GameBot member in members)
            if (AutonomousGroupMemberStall.ShouldForget(member.IsAlive, member.WaitingAtFrontierKeep, member.IsReturningAfterRelease))
                AutonomousGroupMemberStall.Forget(member);
        if (AutonomousRealmRaid.TryConsumeRelease(session.Group, out string raidReason))
        {
            FinishGroupTask(session, raidReason);
            return false;
        }
        var raidView = AutonomousRealmRaid.GetView(session.Group);
        if (raidView != null && !IsAssemblyPhase(session.Phase)) session.Camp = raidView.Camp;
        if (session.ObjectiveKind == eAutonomousObjectiveKind.RvR &&
            AutonomousRvrEventLayer.TryConsumeRelease(session.Id, GameLoop.GameLoopTime, out string eventReason))
        {
            // Owner 2026-11-01: a keep taken, a siege defended or a rally that failed does not dissolve the group. It goes back to
            // patrolling its zone and ends only when its tenure runs out (the TaskClock check below).
            if (session.Phase == "Siege in progress")
            {
                session.Phase = "Choosing group target";
                // Owner 2026-11-06: a regroup that was open when the party joined the siege is still open when the siege ends,
                // and with the phase at "Choosing group target" nobody walks to its point any more: albion-c60e10-009 stood 104,000
                // units from its border keep for ten minutes. The regroup resumes where the leader is; the comrades who wait at the
                // border keep are fetched afterwards by the leader (ChooseRvrDestination), who then goes on from there.
                ResumeRegroupAfterSiege(session, members, "event over");
            }
            Log.Info($"AUTONOMOUS_GROUP_RVR_EVENT_OVER group={session.Id} size={members.Length} reason=\"{eventReason}\" " +
                     $"remainingSeconds={session.TaskClock.RemainingMilliseconds(GameLoop.GameLoopTime) / 1000}; the group goes back to patrol");
        }
        if (session.TaskClock.HasExpired(GameLoop.GameLoopTime) &&
            raidView == null &&
            !RaidRoster.IsReserved(session.Group) &&
            !(session.ObjectiveKind == eAutonomousObjectiveKind.RvR &&
              AutonomousRvrEventLayer.IsForceCommitted(session.Id, GameLoop.GameLoopTime)))
        {
            if (session.ObjectiveKind != eAutonomousObjectiveKind.RvR)
            {
                FinishGroupTask(session, "Shared group task expired");
                return false;
            }
            if (!session.Disbanding)
                BeginDisbanding(session, members);
        }
        if (raidView == null && session.ObjectiveKind == eAutonomousObjectiveKind.GroupPve &&
            !HasViablePveComposition(session, members))
        {
            FinishGroupTask(session, "The PvE party no longer has a viable tank, healer, and attacker roster");
            return false;
        }
        if (members.Length < 2)
        {
            FinishGroupTask(session, "Not enough active members remain for a group");
            return false;
        }

        // Owner 2026-11-25: the relic carrier leads the party from the moment it picks the relic up. The promotion is
        // permanent for the group: a delivered or lost relic does not demote it.
        PromoteRelicCarrier(session, members);
        GameBot leader = ChooseLeader(session, members);
        if (leader == null && raidView == null)
        {
            // Owner 2026-12-08: a raid group all dead before the raid leaves its muster stays in the raid; its members rise and come back.
            if (session.ObjectiveKind == eAutonomousObjectiveKind.RvR && AutonomousRvrEventLayer.IsRaidForceBeforeDeparture(session.Id))
            {
                session.Phase = "Siege in progress";
                WriteSessionMetadata(session, members);
                return true;
            }
            FinishGroupTask(session, "No living group leader remains");
            return false;
        }
        if (session.Disbanding && raidView == null && DisbandArrived(session, members, leader))
        {
            FinishGroupTask(session, "Task ended at the border keep");
            return false;
        }

        // Only enrolled dragon/epic parties use simultaneous hub assembly.
        // Automatic and forced enrollment share this path. Never wait for a
        // leader to finish a continent-wide solo journey before releasing others.
        if (raidView?.Muster == true)
        {
            if (session.RaidMusterEvent != raidView.EventId)
            {
                var previous = session.Rendezvous;
                ushort previousRegion = session.RendezvousRegion;
                session.Rendezvous = new(raidView.Camp.X, raidView.Camp.Y, raidView.Camp.Z);
                session.RendezvousRegion = raidView.Camp.RegionId;
                if (!TryBuildRendezvousSlots(session, members))
                {
                    session.Rendezvous = previous;
                    session.RendezvousRegion = previousRegion;
                    FinishGroupTask(session, "Realm expedition hub formation could not be validated");
                    return false;
                }
                session.RaidMusterEvent = raidView.EventId;
                session.RendezvousName = raidView.Camp.ZoneName;
                session.HeldUnreachableMembers.Clear();
                RebaseAttendance(session, members);
                Log.Info($"REALM_RAID_HUB_ASSEMBLY group={session.Id} event={raidView.EventId} hub={session.RendezvousName} simultaneous=true");
            }
            session.Phase = "Meeting up";
            session.LeaderReadyForAssembly = true;
            session.Camp = raidView.Camp;
            // Deaths on the initial hub journey must not become a delayed wipe
            // signal after the fully reassembled party departs.
            session.Recovery.Observe(RecoveryMembers(session, members, false), false);
            WriteSessionMetadata(session, members);
            return true;
        }
        if (session.RaidMusterEvent != null)
        {
            session.RaidMusterEvent = null;
            session.HeldUnreachableMembers.Clear();
            session.Phase = "Traveling";
            session.Camp = raidView?.Camp;
            StartTaskClock(session, members);
            Log.Info($"REALM_RAID_HUB_DEPARTURE group={session.Id} event={raidView?.EventId} size={members.Length}");
        }

        if (raidView != null)
        {
            // The expedition owns its lifetime. A death, release or distant
            // member must never invoke the ordinary eight-person wipe policy.
            session.Phase = "Traveling";
            session.Camp = raidView.Camp;
            session.RecoveringBetweenPulls = false;
            session.Recovery.Observe(RecoveryMembers(session, members, false), false);
            WriteSessionMetadata(session, members);
            return true;
        }

        // Accept a leader who reached the validated slot on the final pulse
        // before evaluating the deadline. The former ordering could log a
        // staging failure while the controller already displayed "Leader
        // ready", destroying an otherwise valid eight-person party.
        if (session.Phase == "Leader staging" && AtRendezvous(session, leader))
        {
            Vector3 previous = session.Rendezvous;
            session.Rendezvous = new(leader.X, leader.Y, leader.Z);
            if (!TryBuildRendezvousSlots(session, members))
            {
                session.Rendezvous = previous;
                // Recentering is cosmetic. The leader already reached the
                // originally validated slot, so a failed rebuild around its
                // exact feet must not destroy an otherwise valid party.
                TryBuildRendezvousSlots(session, members);
            }
            session.LeaderReadyForAssembly = true;
            session.Phase = "Meeting up";
            RebaseAttendance(session, members);
            Log.Info($"AUTONOMOUS_GROUP_LEADER_READY group={session.Id} leader=\"{leader.Name}\" " +
                     $"town=\"{session.RendezvousName}\" region={session.RendezvousRegion} " +
                     $"rendezvous={(int)session.Rendezvous.X},{(int)session.Rendezvous.Y},{(int)session.Rendezvous.Z}");
        }

        if (raidView == null && HasLeaderStagingTimedOut(session.Phase, session.LeaderStagingDeadlineTick, GameLoop.GameLoopTime))
        {
            OfflineWorldBotRecord record = leader.PersistentRecord;
            Vector3 leaderSlot = session.RendezvousSlots.TryGetValue(MemberKey(leader), out Vector3 resolvedSlot)
                ? resolvedSlot
                : session.Rendezvous;
            Log.Warn("AUTONOMOUS_GROUP_LEADER_STAGING_TIMEOUT " + JsonSerializer.Serialize(new
            {
                group = session.Id, leader = leader.Name, id = leader.DatabaseID,
                level = leader.Level, className = leader.ClassName, realm = GlobalConstants.RealmToName(leader.Realm),
                ordinaryWindowSeconds = LeaderStagingTimeoutMilliseconds / 1000,
                shortenedAfterRepeatedRouteFailure = session.UnreachableRetried.Contains(MemberKey(leader)),
                region = leader.CurrentRegionID, x = leader.X, y = leader.Y, z = leader.Z,
                rendezvousTown = session.RendezvousName, rendezvousRegion = session.RendezvousRegion,
                rendezvousX = session.Rendezvous.X, rendezvousY = session.Rendezvous.Y,
                rendezvousZ = session.Rendezvous.Z,
                rendezvousSlotX = leaderSlot.X, rendezvousSlotY = leaderSlot.Y, rendezvousSlotZ = leaderSlot.Z,
                distanceToCenter = (int)Math.Ceiling(Vector3.Distance(new(leader.X, leader.Y, leader.Z), session.Rendezvous)),
                distanceToSlot = (int)Math.Ceiling(Vector3.Distance(new(leader.X, leader.Y, leader.Z), leaderSlot)),
                moving = leader.IsMoving, riding = leader.IsOnStableMasterRoute,
                activity = record?.Activity, goal = record?.CurrentGoal,
                destination = record?.TravelDestination, routeStatus = record?.ObjectiveProgress,
                members = members.Select(member => member.Name).ToArray()
            }));
            FinishGroupTask(session,
                $"Leader {leader.Name} failed to reach {session.RendezvousName} within the 20-minute staging window");
            return false;
        }

        // Only fights near the leader hold the group (see AutonomousGroupCombat).
        GameBot combatLeader = session.Leader != null && members.Contains(session.Leader) ? session.Leader : null;
        bool groupCombatActive = AutonomousGroupCombat.AnyHoldsGroup(members, combatLeader, GameLoop.GameLoopTime);
        // Owner 2026-11-03 (diagnostics only): when an RvR party starts and stops fighting, who fights what, to read the patrol
        // point and the regroup against the fights (RVR_PATROL_POINT, REGROUP_STARTED).
        if (session.ObjectiveKind == eAutonomousObjectiveKind.RvR && groupCombatActive != (session.FightSinceTick != 0))
        {
            try
            {
                long fightTick = GameLoop.GameLoopTime;
                if (groupCombatActive)
                {
                    session.FightSinceTick = Math.Max(1, fightTick);
                    GameBot[] fighters = members.Where(member => AutonomousGroupCombat.IsFighting(member, fightTick)).ToArray();
                    Log.Info($"RVR_PARTY_FIGHT group={session.Id} state=start phase=\"{session.Phase}\" fighters={fighters.Length}/{members.Length} " +
                             $"region={fighters.FirstOrDefault()?.CurrentRegionID} " +
                             $"at={(int)(fighters.FirstOrDefault()?.X ?? 0)},{(int)(fighters.FirstOrDefault()?.Y ?? 0)} " +
                             $"targets=\"{string.Join(",", fighters.Select(member => member.TargetObject?.Name).Where(name => name != null).Distinct().Take(4))}\"");
                }
                else
                {
                    Log.Info($"RVR_PARTY_FIGHT group={session.Id} state=end phase=\"{session.Phase}\" seconds={(fightTick - session.FightSinceTick) / 1000} " +
                             $"dead={members.Count(member => !member.IsAlive)}/{members.Length}");
                    session.FightSinceTick = 0;
                }
            }
            catch { }
        }
        if (groupCombatActive)
        {
            session.CombatObserved = true;
            session.RecoveringBetweenPulls = false;
        }
        else if (session.CombatObserved && !session.Recovery.IsRegrouping)
        {
            // Near-full resources after a trivial defense do not require an
            // exact-100 rest that no controller branch would initiate. Once a
            // real low-resource recovery begins, keep the existing full-rest
            // contract before the next elective pull.
            session.RecoveringBetweenPulls = members.Any(member => ShouldRecoverAfterGroupCombat(
                session.RecoveringBetweenPulls, member.HealthPercent, member.ManaPercent,
                member.EndurancePercent, member.MaxMana > 0));
            if (!session.RecoveringBetweenPulls)
                session.CombatObserved = false;
        }

        if (session.Phase == "Meeting up" && !(session.ObjectiveKind == eAutonomousObjectiveKind.RvR &&
            AutonomousRvrEventLayer.IsEventForce(session.Id, GameLoop.GameLoopTime)))
        {
            if (raidView == null) ExpelRendezvousNoShows(session, members);
            members = BotMembers(session.Group);
            if (!Sessions.ContainsKey(session.Group))
                return false;
        }

        if (members.Length != session.LockedSize)
        {
            if (session.ObjectiveKind == eAutonomousObjectiveKind.GroupPve)
            {
                FinishGroupTask(session, "The locked PvE party roster changed");
                return false;
            }
            session.LockedSize = members.Length;
            session.Camp = null;
            session.PreferredLevelBonus = RollPreferredLevelBonus(members.Length) - session.WipePenalty;
            if (!IsAssemblyPhase(session.Phase) && !session.Recovery.IsRegrouping)
                session.Phase = "Choosing group target";
        }

        // An active siege replaces the normal wipe rendezvous: each revived
        // member returns directly to the event while its warband stays locked.
        // Its muster and march too (run 8: the Dun Dagda army waited 90 minutes in group rendezvous).
        // Owner 2026-11-03: a group wiped out in a siege leaves it and goes back to patrol; the members wait at the portal keep
        // of their frontier and the ordinary regroup follows.
        // Owner 2026-12-08: not for a raid group before the raid leaves its muster (albion-32bafd-177/178 were recruited while their
        // members waited at the portal keep, read as wiped and put out of the relic raid in the same second).
        if (session.ObjectiveKind == eAutonomousObjectiveKind.RvR &&
            AutonomousRvrEventLayer.IsEventForce(session.Id, GameLoop.GameLoopTime) &&
            !AutonomousRvrEventLayer.IsRaidForceBeforeDeparture(session.Id) &&
            AutonomousGroupRecoveryState.IsWiped(RecoveryMembers(session, members, false)) &&
            AutonomousRvrEventLayer.WithdrawWipedForce(session.Id, GameLoop.GameLoopTime))
        {
            Log.Info($"AUTONOMOUS_GROUP_RVR_WIPED group={session.Id} size={members.Length}; the group leaves the siege and goes back to patrol");
            session.Phase = "Choosing group target";
            // Owner 2026-11-06: a wiped party whose regroup was already open (albion-67aad7-035 and midgard-67aad7-046 stood at their
            // border keep for an hour in "Recovering before travel") keeps the phase of its regroup, as at the end of a siege.
            ResumeRegroupAfterSiege(session, members, "wiped");
        }
        if (session.ObjectiveKind == eAutonomousObjectiveKind.RvR &&
            AutonomousRvrEventLayer.IsEventForce(session.Id, GameLoop.GameLoopTime))
        {
            session.RecoveringBetweenPulls = false;
            session.Phase = "Siege in progress";
            WriteSessionMetadata(session, members);
            return true;
        }
        if (session.ObjectiveKind == eAutonomousObjectiveKind.GroupPve && session.TaskClock.HasStarted)
        {
            bool casualty = members.Any(member => !member.IsAlive);
            if (casualty)
            {
                if (session.Phase != "Waiting for resurrection")
                {
                    session.PhaseBeforeCasualty = session.Phase;
                    session.Phase = "Waiting for resurrection";
                    Log.Info($"AUTONOMOUS_GROUP_RESURRECTION_WAIT group={session.Id} " +
                             $"dead=\"{string.Join(",", members.Where(member => !member.IsAlive).Select(member => member.Name))}\"");
                }
                // Owner 2026-11-18: a PvE group every member of which died in the same episode (one that has already released and
                // walks back counts), at its camp or on the way to it, leaves that camp for a while: the leader chooses another one
                // when the party is back together.
                foreach (GameBot member in members)
                    if (!member.IsAlive || member.IsReturningAfterRelease || member.WaitingAtFrontierKeep)
                        session.WipeEpisode.Add(MemberKey(member));
                if (ShouldBenchCampAfterWipe(session.WipeRecorded, session.Camp != null, members.Length,
                        members.Count(member => session.WipeEpisode.Contains(MemberKey(member)))))
                {
                    session.WipeRecorded = true;
                    session.RejectedDungeonCamps[session.Camp.Id] = GameLoop.GameLoopTime + WipedCampBenchMilliseconds;
                    Log.Warn($"AUTONOMOUS_GROUP_WIPED group={session.Id} camp=\"{session.Camp.Id}\" target=\"{session.Camp.MonsterName}\" " +
                             $"zone=\"{session.Camp.ZoneName}\" phase=\"{session.PhaseBeforeCasualty}\" size={members.Length} " +
                             $"levels=\"{string.Join(",", members.Select(member => (int)member.Level))}\" " +
                             $"benchMinutes={WipedCampBenchMilliseconds / 60_000}");
                    // Owner 2026-12-22: the group may try the frontier, but once wiped out there it hunts elsewhere until its task ends.
                    if (!session.AvoidsFrontierCamps &&
                        AutonomousFrontierCampPolicy.IsOutdoorFrontierCamp(session.Camp.IsFrontier, session.Camp.IsDungeon))
                    {
                        session.AvoidsFrontierCamps = true;
                        Log.Info($"AUTONOMOUS_GROUP_LEAVES_FRONTIER group={session.Id} zone=\"{session.Camp.ZoneName}\" " +
                                 "next camps are chosen outside the frontier while one fits");
                    }
                }
                session.RecoveringBetweenPulls = true;
                foreach (GameBot member in members.Where(member => member.IsAlive))
                    session.CorpseCombatClearSince.Remove(MemberKey(member));
                WriteSessionMetadata(session, members);
                return true;
            }
            if (session.Phase == "Waiting for resurrection")
            {
                // A nearby resurrection already put the whole party back in
                // formation. Record the death once, then recover resources at
                // the current camp instead of sending everybody back to town.
                bool together = RevivedMembersCanReformLocally(members, leader);
                bool localRecovery = session.Recovery.TryResumeLocally(
                    RecoveryMembers(session, members, false), together);
                session.Phase = PhaseAfterCasualty(session.PhaseBeforeCasualty,
                    session.Recovery.IsRegrouping);
                session.PhaseBeforeCasualty = string.Empty;
                session.WipeRecorded = false;
                session.WipeEpisode.Clear();
                session.CorpseCombatClearSince.Clear();
                session.RecoveringBetweenPulls = !MembersReadyForPull(members);
                Log.Info($"AUTONOMOUS_GROUP_CASUALTY_CLEARED group={session.Id} localRecovery={localRecovery} " +
                    $"returning={members.Count(member => member.IsReturningAfterRelease || member.WaitingAtFrontierKeep)}");
            }
        }
        // Owner 2026-11-03: "col combattimento in corso capo e membri devono solo combattere". Run of 11:02: the first death of
        // an RvR party (7 alive of 8) opened the regroup in the middle of the fight, put its point where the fight was, and the
        // leader died there two seconds later. The casualty is not forgotten (a corpse, or a death count above the last one
        // seen, still counts when Observe runs) - the regroup begins when no member of the party fights any more.
        bool fightingRvrParty = session.ObjectiveKind == eAutonomousObjectiveKind.RvR && groupCombatActive &&
                                !session.Recovery.IsRegrouping;
        if (!fightingRvrParty && session.Recovery.Observe(RecoveryMembers(session, members, false), session.TaskClock.HasStarted))
        {
            session.WipePenalty = session.ObjectiveKind == eAutonomousObjectiveKind.GroupPve
                ? AutonomousGroupTargetPolicy.PenaltyAfterWipe((int)Math.Round(members.Average(member => member.Level)),
                    members.Length, session.WipePenalty, session.Camp?.TargetLevel ?? 0)
                : Math.Min(2, session.WipePenalty + 1);
            session.PreferredLevelBonus = RollPreferredLevelBonus(members.Length) - session.WipePenalty;
            session.Camp = null;
            session.DungeonArrivalRegion = 0;
            session.DungeonInteriorStagingPoint = default;
            session.DungeonArrivalHoldUntilTick = 0;
            session.Phase = "Regrouping";
            session.LeaderReadyForAssembly = false;
            session.HeldUnreachableMembers.Clear();
            session.UnreachableSince.Clear();
            session.UnreachableRetried.Clear();
            session.TeleportedToRendezvous.Clear();
            // Owner 2026-11-02: every regroup converges on the leader again, so the point is chosen each time.
            session.RecoveryRendezvousChosen = false;
            session.RegroupAtKeep = false;
            ChooseRecoveryRendezvous(session, members[0].Realm);
            Log.Info($"AUTONOMOUS_GROUP_REGROUP_STARTED group={session.Id} objective={session.ObjectiveKind} " +
                $"members=\"{string.Join(",", members.Select(member => $"{member.Name}:L{member.Level}:deaths={member.PersistentRecord?.DeathCount}:alive={member.IsAlive}"))}\" " +
                $"rendezvous={session.RendezvousRegion}:{session.Rendezvous.X},{session.Rendezvous.Y},{session.Rendezvous.Z} " +
                $"remainingSeconds={session.TaskClock.RemainingMilliseconds(GameLoop.GameLoopTime) / 1000}");
        }
        // Readiness/mesh checks happen at most once per second per PARTY, not
        // once for every member's AI turn. Casualty detection above stays immediate.
        if (session.Recovery.IsRegrouping && session.RaidMusterEvent == null)
        {
            GameBot[] unreachable = members.Where(member =>
                session.UnreachableSince.TryGetValue(MemberKey(member), out long failedAt) &&
                session.HeldUnreachableMembers.Contains(MemberKey(member)) &&
                GameLoop.GameLoopTime - failedAt >=
                    UnreachableRouteRetryMilliseconds + UnreachableRouteGraceMilliseconds &&
                !AtRendezvous(session, member)).ToArray();
            if (unreachable.Length > 0)
            {
                if (session.ObjectiveKind == eAutonomousObjectiveKind.GroupPve)
                {
                    // A single disconnected member should not disband a
                    // recoverable party. The existing roster-reduction path
                    // still requires a tank, healer, and attacker and ends the
                    // task if that viable core has been lost.
                    ReducePvePartyAfterNoShows(session, members, unreachable, GameLoop.GameLoopTime);
                    if (session.Ending) return false;
                    members = BotMembers(session.Group);
                }
                else
                {
                    // Owner 2026-11-01: an RvR group ends only when its time is up. The member without a route stops holding the
                    // regroup (the stall recovery brings it to the leader) and the group goes on.
                    foreach (GameBot member in unreachable)
                    {
                        session.HeldUnreachableMembers.Remove(MemberKey(member));
                        session.UnreachableSince.Remove(MemberKey(member));
                    }
                }
            }
        }
        if (session.Recovery.IsRegrouping && GameLoop.GameLoopTime >= session.NextRecoveryReadinessTick)
        {
            session.NextRecoveryReadinessTick = GameLoop.GameLoopTime + 1_000;
            leader = ChooseLeader(session, members);
            // Owner 2026-11-03: when the leader itself has fallen and released, the regroup is held at its border keep, at the
            // usual spot in front of the gate, as when the party was born; it used to stay where the first casualties fell.
            if (session.ObjectiveKind == eAutonomousObjectiveKind.RvR && !session.RegroupAtKeep && leader != null &&
                leader.IsAlive && leader.WaitingAtFrontierKeep &&
                AutonomousFrontierRelease.TryGateFront(leader.Realm, leader.CurrentRegionID, out Point3D keepGate))
            {
                session.RegroupAtKeep = true;
                session.Rendezvous = new Vector3(keepGate.X, keepGate.Y, keepGate.Z);
                session.RendezvousRegion = leader.CurrentRegionID;
                session.RendezvousName = "its border keep";
                session.LeaderReadyForAssembly = false;
                session.TeleportedToRendezvous.Clear();
                // Owner 2026-11-06: the new point is a new route for everybody. A leader (or a chain of successors) marked as
                // unreachable at the old point stayed held for good: 26 of 73 regroups moved to the keep after the leader was
                // ready never became ready again, some for 80 minutes.
                session.HeldUnreachableMembers.Clear();
                session.UnreachableSince.Clear();
                session.UnreachableRetried.Clear();
                TryBuildRendezvousSlots(session, members);
                Log.Info($"RVR_REGROUP_AT_BORDER_KEEP group={session.Id} leader=\"{leader.Name}\" region={session.RendezvousRegion} " +
                         $"at={keepGate.X},{keepGate.Y}");
            }
            if (!session.LeaderReadyForAssembly && leader != null && AtRendezvous(session, leader))
            {
                Vector3 previous = session.Rendezvous;
                session.Rendezvous = new(leader.X, leader.Y, leader.Z);
                if (TryBuildRendezvousSlots(session, members))
                {
                    session.LeaderReadyForAssembly = true;
                    Log.Info($"AUTONOMOUS_GROUP_REGROUP_LEADER_READY group={session.Id} leader=\"{leader.Name}\" " +
                             $"region={session.RendezvousRegion} rendezvous={(int)session.Rendezvous.X},{(int)session.Rendezvous.Y},{(int)session.Rendezvous.Z}");
                }
                else
                {
                    session.Rendezvous = previous;
                    TryBuildRendezvousSlots(session, members);
                    session.LeaderReadyForAssembly = true;
                    Log.Info($"AUTONOMOUS_GROUP_REGROUP_LEADER_READY group={session.Id} leader=\"{leader.Name}\" " +
                             $"region={session.RendezvousRegion} rendezvous={(int)session.Rendezvous.X},{(int)session.Rendezvous.Y},{(int)session.Rendezvous.Z}");
                }
            }
            // Owner 2026-11-02: "...tranne quelli che hanno fatto release", which wait at their keep until the leader
            // comes within reach; a party of two that loses one still waits for it, as it always did.
            // Owner 2026-11-26: after an event the party is completely reunited at the border keep before a new objective:
            // every member must be there, including the released that are already waiting at the gate.
            AutonomousGroupRecoveryState.Member[] present;
            int settleMinimum;
            if (session.ReturnToBorderKeep)
            {
                present = RecoveryMembers(session, members, true);
                settleMinimum = members.Length;
            }
            else
            {
                present = AutonomousGroupRecoveryState.SettleSet(RecoveryMembers(session, members, true),
                    session.ObjectiveKind == eAutonomousObjectiveKind.RvR, out settleMinimum);
            }
            // Owner 2026-11-12: the regroup is not over while a member at the muster still has buffs to cast (45 s at most).
            bool membersAtMuster = session.LeaderReadyForAssembly && members.All(member => AtRendezvous(session, member));
            if (!membersAtMuster) session.BuffHoldSince = 0;
            if (session.LeaderReadyForAssembly &&
                !(membersAtMuster && BuffHoldActive(session, members, "regroup")) &&
                session.Recovery.TryComplete(present, GameLoop.GameLoopTime, settleMinimum, session.ReturnToBorderKeep))
            {
                session.BuffHoldSince = 0;
                session.ReturnToBorderKeep = false;
                session.Phase = "Choosing group target";
                session.Recovery.AcceptWaiting(RecoveryMembers(session, members, false));
                Log.Info($"AUTONOMOUS_GROUP_REGROUP_READY group={session.Id} size={members.Length} " +
                    $"remainingSeconds={session.TaskClock.RemainingMilliseconds(GameLoop.GameLoopTime) / 1000}");
            }
        }

        bool atMuster = session.Phase == "Meeting up" && members.All(member => AtRendezvous(session, member));
        if (!atMuster && session.Phase == "Meeting up") session.BuffHoldSince = 0;
        // Owner 2026-11-12: the party does not set out while a member still has buffs to cast (45 s at most).
        if (atMuster && BuffHoldActive(session, members, "assembly"))
        {
            WriteSessionMetadata(session, members);
            return true;
        }

        if (atMuster)
        {
            session.BuffHoldSince = 0;
            session.Phase = "Choosing group target";
            // The camp planned at formation: the party met at the town nearest it and goes straight there.
            if (session.ObjectiveKind == eAutonomousObjectiveKind.GroupPve && session.PlannedCamp is { } planned)
            {
                session.PlannedCamp = null;
                AssignCamp(session, planned, members);
            }
            // PvE starts when the leader publishes the actual outbound camp.
            // RvR heads out through its director as soon as assembly completes.
            if (session.ObjectiveKind == eAutonomousObjectiveKind.RvR)
            {
                StartTaskClock(session, members);
                // Owner 2026-11-01: an RvR group begins with a patrol counted from its assembly (thirty minutes since 2026-11-01).
                AutonomousRvrPatrolLock.Begin(session.Id, GameLoop.GameLoopTime);
            }
            Log.Info($"AUTONOMOUS_GROUP_ASSEMBLED group={session.Id} realm={members[0].Realm} size={members.Length} " +
                     $"members=\"{string.Join(",", members.Select(member => member.Name))}\" " +
                     $"region={members[0].CurrentRegionID} rendezvous={(int)session.Rendezvous.X},{(int)session.Rendezvous.Y},{(int)session.Rendezvous.Z}");
        }

        WriteSessionMetadata(session, members);
        return true;
    }

    private static bool RevivedMembersCanReformLocally(GameBot[] members, GameBot leader)
    {
        if (leader?.CurrentRegion == null || members == null || members.Length < 2)
            return false;
        IPathfindingMgr nav = PathfindingProvider.Instance;
        Zone destinationZone = leader.CurrentZone;
        if (destinationZone == null || !nav.IsAvailable || !nav.HasNavmesh(destinationZone) ||
            !AutonomousNavigationSurface.TryFloor(nav, destinationZone,
                new(leader.X, leader.Y, leader.Z), out Vector3 destination))
            return false;
        foreach (GameBot member in members)
        {
            if (member == leader)
                continue;
            bool sameRegion = member.CurrentRegionID == leader.CurrentRegionID;
            bool sameZone = member.CurrentZone == destinationZone;
            int distance = member.GetDistanceTo(leader);
            if (!sameRegion || !sameZone || distance > 1_800 ||
                !AutonomousNavigationSurface.TryFloor(nav, destinationZone,
                    new(member.X, member.Y, member.Z), out Vector3 start))
                return false;
            // Proximity is not connectivity: two Koalinth rooms may be only a
            // few units apart across a wall. Both complete corridors must be
            // proved on the same floor so one-way drops also cannot masquerade
            // as a locally reunited party. Missing mesh proof means regroup.
            bool connectedBothWays = HasExactLocalCorridor(nav, destinationZone, start, destination) &&
                HasExactLocalCorridor(nav, destinationZone, destination, start);
            if (!CanCountLocalRevival(distance, sameRegion, sameZone, true, connectedBothWays))
                return false;
        }
        return true;
    }

    public static bool CanCountLocalRevival(int distance, bool sameRegion, bool sameZone,
        bool hasNavmeshProof, bool connectedBothWays) =>
        distance >= 0 && distance <= 1_800 && sameRegion && sameZone &&
        hasNavmeshProof && connectedBothWays;

    private static bool HasExactLocalCorridor(IPathfindingMgr nav, Zone zone, Vector3 start, Vector3 end)
    {
        // The ordinary route helper deliberately accepts a partial path that
        // ends within 48 units. That is useful for movement but could mistake
        // a thin wall between neighboring dungeon rooms for a local reunion.
        // Require Detour's actual complete path in both directions here.
        Span<WrappedPathfindingNode> nodes = stackalloc WrappedPathfindingNode[256];
        try
        {
            PathfindingResult result = nav.GetPathStraight(zone, start, end, nav.DefaultFilters, nodes);
            return IsCompleteLocalReunionSegment(result, nodes, start, end);
        }
        catch
        {
            // Mesh failure cannot be treated as evidence of local reunion.
            return false;
        }
    }

    public static bool IsCompleteLocalReunionSegment(PathfindingResult result,
        ReadOnlySpan<WrappedPathfindingNode> nodes, Vector3 start, Vector3 end) =>
        result.Status == PathfindingStatus.PathFound && result.NodeCount > 0 &&
        result.NodeCount <= nodes.Length &&
        Vector3.DistanceSquared(nodes[0].Position, start) <= 48 * 48 &&
        Vector3.DistanceSquared(nodes[result.NodeCount - 1].Position, end) <= 48 * 48;

    /// <summary>
    /// The longest a party waits at its muster for the buffs to finish before it goes anyway (a caster without power, a target out of reach).
    /// Owner 2026-11-21: five minutes (it was three): two parties of an army of 36 left the Hibernia Portal Keep after 187 and 253 seconds
    /// with the Warden, the Druids and the Mentalists still casting on the pets of the party.
    /// </summary>
    public const long BuffHoldCapMilliseconds = 300_000;

    /// <summary>
    /// Owner 2026-11-12: "il capo tende a partire prima che i vari membri abbiano finito di castare i buff". The wait ends when nobody
    /// has a buff left to cast, when anyone is fighting (the party reacts as it always did), or at the cap. Pure.
    /// </summary>
    public static bool BuffHoldDone(long heldMilliseconds, bool anyoneFighting, int membersStillBuffing) =>
        anyoneFighting || membersStillBuffing == 0 || heldMilliseconds >= BuffHoldCapMilliseconds;

    /// <summary>Owner 2026-11-27: the members that still have a buff to cast, shared by the RvR and battleground holds.</summary>
    public static GameBot[] MembersStillBuffing(IEnumerable<GameBot> members, long now) =>
        members.Where(member => member.IsAlive && member.Brain is BotBrain brain && !brain.BuffsSettled(now)).ToArray();

    /// <summary>Owner 2026-11-27: a living member of the party is fighting or has aggro, shared by the holds.</summary>
    public static bool AnyoneFighting(IEnumerable<GameBot> members) =>
        members.Any(member => member.IsAlive &&
            (member.InCombat || member.IsAttacking || (member.Brain as BotBrain)?.HasAggro == true));

    /// <summary>
    /// True while this bot's party is waiting at its muster for the buffs to finish. The primary caster-pet classes, which skip the
    /// buff pass while they have no camp, run it during this wait.
    /// </summary>
    public static bool IsBuffHold(GameBot bot)
    {
        if (bot?.Group == null) return false;
        lock (Sync)
            return TryGetSession(bot.Group, out Session session) && session.BuffHoldSince != 0 && !session.BuffHoldFinished &&
                   GameLoop.GameLoopTime - session.BuffHoldSince < BuffHoldCapMilliseconds;
    }

    /// <summary>True while a party that is all at its muster should still wait for its buffs. Starts its own clock the first time.</summary>
    private static bool BuffHoldActive(Session session, GameBot[] members, string where)
    {
        if (session.BuffHoldFinished) return false;
        long now = GameLoop.GameLoopTime;
        bool starting = session.BuffHoldSince == 0;
        if (starting) session.BuffHoldSince = now;
        bool fighting = AnyoneFighting(members);
        GameBot[] buffing = MembersStillBuffing(members, now);
        long held = now - session.BuffHoldSince;
        if (BuffHoldDone(held, fighting, buffing.Length))
        {
            session.BuffHoldFinished = true;
            if (!starting)
                Log.Info($"AUTONOMOUS_GROUP_BUFF_HOLD_DONE group={session.Id} where={where} waitedSeconds={held / 1000} " +
                         $"reason={(fighting ? "fighting" : buffing.Length == 0 ? "settled" : "cap")} stillBuffing=\"{string.Join(",", buffing.Select(member => member.Name))}\"" +
                         (buffing.Length == 0 ? string.Empty : $" why=\"{string.Join(" | ", buffing.Take(4).Select(member => (member.Brain as BotBrain)?.BuffDiagnostics(now)))}\""));
            return false;
        }

        if (starting)
            Log.Info($"AUTONOMOUS_GROUP_BUFF_HOLD group={session.Id} where={where} stillBuffing=\"{string.Join(",", buffing.Select(member => member.Name))}\"");
        return true;
    }

    /// <summary>Owner 2026-11-17: the leader of an RvR party on the road counts as stopped after this long on its feet (a fight included).</summary>
    public const long TravelBuffHoldStopMilliseconds = 1_000;

    /// <summary>Owner 2026-11-17: a member counts for the wait on the road when it is within a buff's cast reach of its leader. The group and
    /// realm buffs of the database reach 700 to 2,000 units, most of them 1,000 or 1,500.</summary>
    public const int BuffCastReach = 1_500;

    /// <summary>After a wait on the road ended at its cap, the next stop is not held before this has passed.</summary>
    public const long TravelBuffHoldRearmMilliseconds = 60_000;

    /// <summary>
    /// Owner 2026-11-17: "voglio che si attivi quando il capo si ferma per altre ragioni". A leader on patrol or on the march that has
    /// stopped, for whatever reason (a fight, a straggler), does not go on while a member of its party still has buffs to cast: the
    /// muster's wait for the buffs (BuffHoldActive, 300 s at most) runs on the road too. True while the leader should stay where it is.
    /// </summary>
    public static bool HoldForBuffsAtStop(GameBot leader, long stoodMilliseconds, string where)
    {
        if (leader?.Group == null) return false;
        lock (Sync)
        {
            if (!TryGetSession(leader.Group, out Session session) || session.ObjectiveKind != eAutonomousObjectiveKind.RvR ||
                session.Leader != leader || session.Disbanding || session.Phase == "Regrouping" || IsAssemblyPhase(session.Phase))
                return false;
            long now = GameLoop.GameLoopTime;
            if (session.BuffHoldFinished)
            {
                // Ended at its cap: wait a minute before the next one. Any other end already re-armed itself below.
                if (now - session.TravelBuffHoldCapTick < TravelBuffHoldRearmMilliseconds) return false;
                session.BuffHoldSince = 0;
            }
            if (session.BuffHoldSince == 0 && stoodMilliseconds < TravelBuffHoldStopMilliseconds) return false;
            long since = session.BuffHoldSince;
            // Only the members that are there count: not the dead, not those who released and wait at their border keep or walk back,
            // not those in another region or out of a buff's cast reach (the leader waits for those on its own).
            GameBot[] present = BotMembers(leader.Group).Where(member => member == leader ||
                member.IsAlive && !member.WaitingAtFrontierKeep && !member.IsReturningAfterRelease &&
                member.CurrentRegionID == leader.CurrentRegionID &&
                member.GetDistanceTo(leader) <= BuffCastReach).ToArray();
            if (since == 0)
            {
                // A wait starts only for a member that stands and has not declared its buffs done. A walking member is never "settled"
                // (its scan is skipped on the road), so the pause of a leader that stumbles mid-march would stop a column whose members
                // are all walking; the leader's own wait for stragglers covers those.
                if (!present.Any(member => !member.IsMoving && member.Brain is BotBrain brain && !brain.BuffsSettled(now)))
                    return false;
                // The first scan of every member now, not at its next turn of up to eight seconds.
                foreach (GameBot member in present)
                    (member.Brain as BotBrain)?.RequestBuffScan();
            }
            if (BuffHoldActive(session, present, where)) return true;
            if (since != 0 && now - since >= BuffHoldCapMilliseconds)
                session.TravelBuffHoldCapTick = now;
            else
                session.BuffHoldSince = 0;
            return false;
        }
    }

    /// <summary>Owner 2026-11-17: the leader fights or walks on before the wait for the buffs on the road is over: it ends, so the members'
    /// "waiting for the buffs" state does not outlive it.</summary>
    public static void EndTravelBuffHold(GameBot leader)
    {
        if (leader?.Group == null) return;
        lock (Sync)
        {
            if (TryGetSession(leader.Group, out Session session) && session.Phase != "Regrouping" && !IsAssemblyPhase(session.Phase) &&
                session.BuffHoldSince != 0 && !session.BuffHoldFinished)
                session.BuffHoldSince = 0;
        }
    }

    private static bool AtRendezvous(Session session, GameBot member) =>
        // Physical attendance is authoritative. IsReturningAfterRelease can
        // remain set for a pulse after a living bot has already reached its
        // assigned slot; rejecting that real arrival produced leader timeouts
        // with distanceToSlot=1 and activity="Leader ready".
        member.IsAlive && !member.IsOnStableMasterRoute &&
        member.CurrentRegionID == session.RendezvousRegion &&
        (AtSlot(session, member) || FollowsLeaderAtRendezvous(session, member));

    private static bool AtSlot(Session session, GameBot member) =>
        AutonomousRendezvousAttendance.IsAtSlot(new(member.X, member.Y, member.Z),
            session.RendezvousSlots.TryGetValue(MemberKey(member), out Vector3 slot)
                ? slot
                : FormationPoint(member, session.Rendezvous,
                    RendezvousIsTight(session)), RendezvousIsTight(session));

    // Owner 2026-11-03: an RvR member holds its leader like a companion (HandleGroupRendezvous), so it never walks to its own
    // slot. Run of 16:09-16:30: Oisric stood 80.02 units from a slot whose radius is 80 and the whole party waited twenty
    // minutes for him. Once the leader is at its slot, a member close to the leader counts as being at the rendezvous.
    // Owner 2026-11-28: horizontal radius with a vertical tolerance; a member on a ledge above the leader no longer waits
    // for the twenty-minute no-show teleport (Torenvald's squad, 34 minutes in a battleground).
    private static bool FollowsLeaderAtRendezvous(Session session, GameBot member) =>
        session.ObjectiveKind == eAutonomousObjectiveKind.RvR && session.Leader is { IsAlive: true } leader &&
        leader != member && leader.CurrentRegionID == member.CurrentRegionID &&
        AutonomousRendezvousAttendance.FollowsLeader(leader, member, AtSlot(session, leader));

    private static bool RendezvousIsTight(Session session)
    {
        Region region = WorldMgr.GetRegion(session.RendezvousRegion);
        Zone zone = region?.GetZone((int)session.Rendezvous.X, (int)session.Rendezvous.Y);
        return region?.IsDungeon == true || zone?.IsDungeon == true;
    }

    private static void StartTaskClock(Session session, GameBot[] members)
    {
        if (!session.TaskClock.Start(GameLoop.GameLoopTime, DateTime.UtcNow))
            return;
        Log.Info($"AUTONOMOUS_GROUP_TASK_STARTED group={session.Id} objective={session.ObjectiveKind} " +
                 $"size={members.Length} remainingSeconds={session.TaskClock.RemainingMilliseconds(GameLoop.GameLoopTime) / 1000} " +
                 $"expiresUtc={session.TaskClock.ExpiresUtc:O}");
    }

    /// <summary>How long a member may keep the party waiting, with the leader ready, before it is put on the rendezvous.</summary>
    public const long StragglerWaitMilliseconds = 2 * 60_000;
    /// <summary>Set on a member put on the rendezvous; its controller then drops the route it was following.</summary>
    public const string StragglerRouteResetKey = "StragglerRouteReset";
    /// <summary>A straggler nearer than this walks the last stretch itself.</summary>
    public const int StragglerFarDistance = 12_000;

    /// <summary>
    /// Owner 2026-11-03: "usare il moveto in modo intelligente e solo se proprio necessario". A member that is still far
    /// from the rendezvous two minutes after its leader was ready (a bot logged in elsewhere, a death far away) is put on the
    /// rendezvous once. Never across a region (frontier crossings always use the portals), never a member that is dead, fighting,
    /// riding or released, and never twice.
    /// </summary>
    public static bool ShouldMoveStraggler(bool rvr, bool leaderReady, bool memberFree, bool alreadyMoved, bool sameRegion,
        double distance, long waitedMilliseconds) =>
        rvr && leaderReady && memberFree && !alreadyMoved && sameRegion &&
        distance > StragglerFarDistance && waitedMilliseconds >= StragglerWaitMilliseconds;

    private static bool TeleportMemberToRendezvous(Session session, GameBot member, string reason)
    {
        Vector3 rally = session.Rendezvous;
        ushort region = session.RendezvousRegion;
        string taskBefore = DescribeMemberTask(member);
        member.StopMovingOnPath();
        member.StopMoving();
        member.TempProperties.SetProperty(StragglerRouteResetKey, true);
        session.TeleportedToRendezvous.Add(MemberKey(member));
        if (member.MoveTo(new GameLocation($"{session.RendezvousName} rally", region,
                (int)rally.X, (int)rally.Y, (int)rally.Z)))
        {
            member.CompleteFrontierPickup("teleport");
            session.HeldUnreachableMembers.Remove(MemberKey(member));
            session.UnreachableSince.Remove(MemberKey(member));
            session.UnreachableRetried.Remove(MemberKey(member));
            Log.Info($"RVR_MEMBER_TELEPORTED_TO_RENDEZVOUS group={session.Id} bot=\"{member.Name}\" " +
                     $"to={(int)rally.X},{(int)rally.Y},{(int)rally.Z} region={region} town=\"{session.RendezvousName}\" " +
                     $"reason=\"{reason}\" taskBefore={taskBefore}");
            return true;
        }
        session.TeleportedToRendezvous.Remove(MemberKey(member));
        Log.Warn($"RVR_MEMBER_TELEPORT_FAILED group={session.Id} bot=\"{member.Name}\" id={member.DatabaseID} " +
                 $"from={member.CurrentRegionID}:{(int)member.X},{(int)member.Y},{(int)member.Z} " +
                 $"to={region}:{(int)rally.X},{(int)rally.Y},{(int)rally.Z} reason=\"{reason}\"");
        return false;
    }

    private static void MoveFarStragglers(Session session, GameBot[] members, long now)
    {
        if (session.ObjectiveKind != eAutonomousObjectiveKind.RvR || !session.LeaderReadyForAssembly) return;
        foreach (GameBot member in members)
        {
            if (member == session.Leader || AtRendezvous(session, member)) continue;
            bool free = member.IsAlive && !member.InCombat && !member.IsAttacking && !member.IsReturningAfterRelease &&
                        !member.IsOnStableMasterRoute && !member.WaitingAtFrontierKeep;
            bool sameRegion = member.CurrentRegionID == session.RendezvousRegion;
            double distance = sameRegion
                ? Math.Sqrt(Math.Pow(member.X - session.Rendezvous.X, 2) + Math.Pow(member.Y - session.Rendezvous.Y, 2)) : double.MaxValue;
            long waited = session.Attendance.WaitedMilliseconds(member.DatabaseID, now);
            if (!ShouldMoveStraggler(true, true, free, session.TeleportedToRendezvous.Contains(MemberKey(member)),
                    sameRegion, distance, waited)) continue;
            Vector3 rally = session.Rendezvous;
            session.TeleportedToRendezvous.Add(MemberKey(member));
            string taskBefore = DescribeMemberTask(member);
            member.TempProperties.SetProperty(StragglerMovedAtKey, now);
            // Owner 2026-11-06: the member keeps no route from where it stood. Its own turn drops the old route state
            // (FollowDynamicGroupLeader reads this mark) and it starts from the rendezvous.
            member.StopMovingOnPath();
            member.StopMoving();
            member.TempProperties.SetProperty(StragglerRouteResetKey, true);
            if (member.MoveTo(new GameLocation($"{session.RendezvousName} rally", session.RendezvousRegion,
                    (int)rally.X, (int)rally.Y, (int)rally.Z)))
                Log.Info($"RVR_STRAGGLER_MOVED_TO_RENDEZVOUS group={session.Id} bot=\"{member.Name}\" id={member.DatabaseID} " +
                         $"distance={(int)distance} waitedSeconds={waited / 1000} to={(int)rally.X},{(int)rally.Y},{(int)rally.Z} " +
                         $"region={session.RendezvousRegion} taskBefore={taskBefore}");
        }

        // Diagnostics: 30 seconds after the move, where is the straggler and what is it doing (it used to walk away again).
        foreach (GameBot member in members)
        {
            long movedAt = member.TempProperties.GetProperty<long>(StragglerMovedAtKey);
            if (movedAt == 0 || now - movedAt < 30_000) continue;
            member.TempProperties.RemoveProperty(StragglerMovedAtKey);
            double away = member.CurrentRegionID == session.RendezvousRegion
                ? Math.Sqrt(Math.Pow(member.X - session.Rendezvous.X, 2) + Math.Pow(member.Y - session.Rendezvous.Y, 2)) : double.MaxValue;
            Log.Info($"RVR_STRAGGLER_AFTER_MOVE group={session.Id} bot=\"{member.Name}\" id={member.DatabaseID} secondsAfter={(now - movedAt) / 1000} " +
                     $"distanceToRendezvous={(away == double.MaxValue ? -1 : (int)away)} region={member.CurrentRegionID} " +
                     $"at={member.X},{member.Y},{member.Z} moving={member.IsMoving} onStableRoute={member.IsOnStableMasterRoute} " +
                     $"task={DescribeMemberTask(member)}");
        }
    }

    private const string StragglerTraceAtKey = "StragglerTraceAt";

    /// <summary>
    /// Owner 2026-11-07: 28% of the members put on the rendezvous (89 of 322) stood more than 300 units from it 30 seconds later, 40
    /// of them over 1,000, two of them in the void for 18 minutes. For fifteen seconds after the move, once a second, where the member
    /// is, how fast it moves, where it heads and what its mover holds. Called from the member's own turn.
    /// </summary>
    public static void TraceStragglerAfterMove(GameBot member)
    {
        long movedAt = member.TempProperties.GetProperty<long>(StragglerMovedAtKey);
        if (movedAt == 0) return;
        long now = GameLoop.GameLoopTime;
        long since = now - movedAt;
        if (since < 0 || since > 15_000) return;
        if (now - member.TempProperties.GetProperty<long>(StragglerTraceAtKey) < 1_000) return;
        member.TempProperties.SetProperty(StragglerTraceAtKey, now);
        string route = member.movementComponent is NpcMovementComponent mover ? mover.DescribeRouteState() : "-";
        string heading = member.movementComponent is NpcMovementComponent { IsDestinationValid: true } moving
            ? $"{(int)moving.Destination.X},{(int)moving.Destination.Y},{(int)moving.Destination.Z}" : "none";
        Log.Info($"RVR_STRAGGLER_TRACE bot=\"{member.Name}\" id={member.DatabaseID} msAfter={since} at={member.X},{member.Y},{member.Z} " +
                 $"moving={member.IsMoving} speed={member.CurrentSpeed} heading={heading} follow={member.movementComponent?.FollowTarget?.Name} " +
                 $"route={route} activity=\"{member.PersistentRecord?.Activity}\"");
    }

    private const string StragglerMovedAtKey = "StragglerMovedAt";

    private static string DescribeMemberTask(GameBot member)
    {
        var record = member.PersistentRecord;
        return $"activity=\"{record?.Activity}\" phase=\"{record?.ObjectivePhase}\" goal=\"{record?.CurrentGoal}\" " +
               $"destination=\"{record?.TravelDestination}\" progress=\"{record?.ObjectiveProgress}\" target=\"{record?.TargetName}\"";
    }

    private static void ExpelRendezvousNoShows(Session session, GameBot[] members)
    {
        long now = GameLoop.GameLoopTime;
        if (now < session.NextAttendanceTick)
            return;
        session.NextAttendanceTick = now + 5_000;
        MoveFarStragglers(session, members, now);
        foreach (GameBot member in members)
        {
            int deathCount = member.PersistentRecord?.DeathCount ?? 0;
            // Read before ReachedDeathLimit moves the member's deadline to now; read after, it is always the full wait.
            long waitedMs = session.Attendance.WaitedMilliseconds(member.DatabaseID, now);
            if (session.Attendance.ReachedDeathLimit(member.DatabaseID, deathCount, now))
                Log.Warn($"AUTONOMOUS_GROUP_MEETUP_DEATHS group={session.Id} bot={member.Name} id={member.DatabaseID} " +
                         $"level={member.Level} deaths={session.Attendance.DeathsSinceStart(member.DatabaseID, deathCount)} " +
                         $"waitedSeconds={waitedMs / 1000} region={member.CurrentRegionID} " +
                         $"at={(int)member.X},{(int)member.Y} rendezvous={(int)session.Rendezvous.X},{(int)session.Rendezvous.Y}");
        }
        // Capture attendance before removals shift group indexes/formation slots.
        GameBot[] missing = members.Where(member =>
            session.Attendance.Observe(member.DatabaseID, now, AtRendezvous(session, member))).ToArray();
        if (missing.Length == 0)
            return;
        if (session.ObjectiveKind == eAutonomousObjectiveKind.GroupPve)
        {
            foreach (GameBot member in missing)
                LogNoShow(session, member, now);
            ReducePvePartyAfterNoShows(session, members, missing, now);
            return;
        }
        // Owner 2026-11-23: instead of removing an RvR no-show, teleport it to the rendezvous and keep it in the party.
        // Log the full state first (coordinates, activity, distance, deaths, waited time), then the teleport result; the
        // attendance gets a fresh window and a failed teleport is retried on the next pass.
        foreach (GameBot member in missing)
        {
            LogNoShow(session, member, now, "AUTONOMOUS_GROUP_NO_SHOW_TELEPORTED");
            bool moved = false;
            if (member.IsAlive)
                moved = TeleportMemberToRendezvous(session, member, "no-show deadline: teleported to the rendezvous");
            else
                Log.Warn($"AUTONOMOUS_GROUP_NO_SHOW_TELEPORT_SKIPPED group={session.Id} bot=\"{member.Name}\" " +
                         $"id={member.DatabaseID} reason=\"dead; waiting for its release\"");
            // A successful teleport gets the normal travel window; a failed one is retried after thirty seconds, so the
            // party is not held for another full meetup timeout.
            if (moved)
                session.Attendance.Hold(member.DatabaseID, now);
            else
                session.Attendance.LimitDeadline(member.DatabaseID, now, 30_000);
        }
    }

    private static void RebaseAttendance(Session session, GameBot[] members, bool preserveDeadlines = false)
    {
        long now = GameLoop.GameLoopTime;
        if (preserveDeadlines)
            session.Attendance.RebaseAfterRosterReduction(members.Select(MemberKey), now);
        else
            session.Attendance.Rebase(members.Select(MemberKey), now);
        foreach (GameBot member in members)
            session.Attendance.Observe(MemberKey(member), now, AtRendezvous(session, member));
    }

    /// <summary>
    /// PvE parties may continue after a route failure removes one or more
    /// meetup no-shows.  The initial roster is still formed with eight bots;
    /// this predicate only governs safe continuation after that point.
    /// Realm-event and RvR parties do not use this rule.
    /// </summary>
    private static bool HasViablePveComposition(Session session, GameBot[] members)
    {
        if (session == null || members == null || members.Length < 3 ||
            members.Any(member => !session.PveRoles.ContainsKey(MemberKey(member))))
            return false;

        int tanks = members.Count(member => session.PveRoles[MemberKey(member)] == BotPveGroupRole.Tank);
        int healers = members.Count(member => session.PveRoles[MemberKey(member)] == BotPveGroupRole.Healer);
        int attackers = members.Count(member => session.PveRoles[MemberKey(member)] == BotPveGroupRole.Attacker);
        return tanks > 0 && healers > 0 && attackers > 0;
    }

    private static void ReducePvePartyAfterNoShows(Session session, GameBot[] members,
        GameBot[] missing, long now)
    {
        if (session == null || members == null || missing == null || missing.Length == 0)
            return;

        session.ProcessingAttendanceRemovals = true;
        try
        {
            foreach (GameBot member in missing)
            {
                long key = MemberKey(member);
                session.PveRoles.Remove(key);
                session.HeldUnreachableMembers.Remove(key);
                session.UnreachableSince.Remove(key);
                session.UnreachableRetried.Remove(key);
                session.Group.RemoveMember(member, retainSingleRemainingMember: true);
                AutonomousObjectiveAssignments.BeginSoloAfterGroupTask(member,
                    "Could not reach the PvE rendezvous; choosing independent work");
            }
        }
        finally
        {
            session.ProcessingAttendanceRemovals = false;
        }

        GameBot[] remaining = BotMembers(session.Group);
        session.LockedSize = remaining.Length;
        session.Camp = null;
        session.PreferredLevelBonus = RollPreferredLevelBonus(remaining.Length) - session.WipePenalty;
        if (!HasViablePveComposition(session, remaining))
        {
            FinishGroupTask(session,
                $"PvE meetup lost {string.Join(", ", missing.Select(member => member.Name))} and no viable core roster remained");
            return;
        }

        GameBot leader = ChooseLeader(session, remaining);
        if (leader == null)
        {
            FinishGroupTask(session, "No living PvE leader remained after unreachable members were released");
            return;
        }

        if (missing.Contains(session.Leader))
        {
            session.Leader = leader;
            if (!TryChooseRendezvous(leader, session.ObjectiveKind, out Vector3 point,
                    out string name, out ushort region))
            {
                FinishGroupTask(session, "No validated replacement PvE rendezvous was reachable");
                return;
            }
            session.Rendezvous = point;
            session.RendezvousName = name;
            session.RendezvousRegion = region;
            session.Phase = "Leader staging";
            session.LeaderReadyForAssembly = false;
            session.TeleportedToRendezvous.Clear();
            session.Attendance.Reset();
            session.LeaderStagingDeadlineTick = now + LeaderStagingTimeoutMilliseconds;
            session.LeaderStagingDeadlineUtc = DateTime.UtcNow.AddMilliseconds(LeaderStagingTimeoutMilliseconds);
        }

        if (!TryBuildRendezvousSlots(session, remaining))
        {
            FinishGroupTask(session, "The reduced PvE party had no valid formation slots");
            return;
        }

        RebaseAttendance(session, remaining, preserveDeadlines: true);
        Log.Warn($"AUTONOMOUS_GROUP_PARTIAL_ROSTER group={session.Id} " +
                 $"removed=\"{string.Join(",", missing.Select(member => member.Name))}\" " +
                 $"remaining={remaining.Length} reason=unreachable-rendezvous action=continue");
        WriteSessionMetadata(session, remaining);
    }

    /// <summary>
    /// Owner 2026-11-03: "quando un bot rvr esce da un gruppo ... ritorni nello stato in cui è appena dopo il login".
    /// An expelled or released comrade kept WaitingAtFrontierKeep switched on with no party left to wait for, and the
    /// frontier force id it still carried could send it through a portal with a dead force; both are cleared here, so
    /// the bot goes back to the state it had the moment it entered the world.
    /// </summary>
    internal static void ResetRvrAfterGroupExit(GameBot member, string reason)
    {
        if (member == null)
            return;
        bool wasWaiting = member.WaitingAtFrontierKeep;
        member.CompleteFrontierPickup("left-party");
        member.TempProperties.RemoveProperty("RvrEventForce");
        if (wasWaiting)
            Log.Info($"AUTONOMOUS_RVR_STATE_RESET bot=\"{member.Name}\" id={member.DatabaseID} " +
                     $"reason=\"{reason}\" wasWaitingAtFrontierKeep=True");
        member.MarkAutonomousStateDirty();
    }

    /// <summary>One member of a group that is going to its border keep, as the dissolution reads it.</summary>
    public readonly record struct DisbandMember(bool Alive, bool WaitingAtKeep, bool InLeaderRegion, float DistanceToLeader);

    /// <summary>
    /// True when the group may dissolve: its leader stands at the border keep and every living member is there - waiting at the keep
    /// after a release, or within DisbandGatherRadius of the leader in its region. The dead do not hold it. Pure.
    /// </summary>
    public static bool DisbandComplete(bool leaderAtKeep, IEnumerable<DisbandMember> members) =>
        leaderAtKeep && members.All(member => !member.Alive || member.WaitingAtKeep ||
                                              member.InLeaderRegion && member.DistanceToLeader <= DisbandGatherRadius);

    /// <summary>Owner 2026-11-22: the leader of a disbanding group leaves for the border keep even while a regroup
    /// still vetoes every pull; the hold before a new pull must not keep it standing.</summary>
    public static bool DisbandLeaderMustLeave(bool disbanding, bool isLeader) => disbanding && isLeader;

    /// <summary>
    /// Owner 2026-11-14: the task time is up. The group's new destination is the nearest border keep (the leader's decision, as for any
    /// other destination: the party follows it, fights and supports as on any march) and it dissolves when it has arrived.
    /// </summary>
    private static void BeginDisbanding(Session session, GameBot[] members)
    {
        session.Disbanding = true;
        // The group takes no part in a new event while it goes home.
        AutonomousRvrEventLayer.RemoveForce(session.Id);
        foreach (GameBot member in members)
            member.TempProperties.RemoveProperty(DisbandArrivedKey);
        Log.Info($"AUTONOMOUS_GROUP_DISBAND_STARTED group={session.Id} size={members.Length} phase=\"{session.Phase}\" " +
                 $"leader=\"{ChooseLeader(session, members)?.Name}\"; the destination is the nearest border keep");
        WriteSessionMetadata(session, members);
    }

    private static bool DisbandArrived(Session session, GameBot[] members, GameBot leader)
    {
        bool leaderAtKeep = leader.WaitingAtFrontierKeep || leader.TempProperties.GetProperty<bool>(DisbandArrivedKey);
        return DisbandComplete(leaderAtKeep, members.Select(member => new DisbandMember(member.IsAlive, member.WaitingAtFrontierKeep,
            member == leader || member.CurrentRegionID == leader.CurrentRegionID,
            member == leader || member.CurrentRegionID != leader.CurrentRegionID ? 0 : member.GetDistanceTo(leader))));
    }

    private static void DissolveSmallRvrGroup(Session session, GameBot[] members)
    {
        FinishGroupTask(session, $"The group fell to {members.Length} members, below the minimum of {AutonomousRvrFormation.SmallestGroup}");
        foreach (GameBot member in members)
            AutonomousObjectiveAssignments.BeginSoloAfterGroupTask(member, "The group was dissolved: fewer than seven members");
    }

    private static void FinishGroupTask(Session session, string reason)
    {
        if (session == null || session.Ending)
            return;
        session.Ending = true;
        GameBot[] members = AllBotMembers(session.Group);
        // A raid group whose task ends (it fell apart) leaves the raid; before the raid leaves its muster a wiped or leaderless
        // raid group is kept (owner 2026-12-08), so only a group that really breaks up gets here then.
        string raidId = RaidRoster.RaidOf(session.Group);
        if (raidId != null && RaidRoster.Drop(session.Group))
            Log.Info($"RAID_GROUP_LOST raid={raidId} group={session.Id} size={members.Length} reason=\"{reason}\"");
        if (session.ObjectiveKind == eAutonomousObjectiveKind.RvR)
            AutonomousRvrEventLayer.RemoveForce(session.Id);
        Log.Info($"AUTONOMOUS_GROUP_TASK_ENDED group={session.Id} objective={session.ObjectiveKind} " +
                 $"size={members.Length} members=\"{string.Join(",", members.Select(member => member.Name))}\" reason=\"{reason}\"");
        Log.Info("AUTONOMOUS_GROUP_OUTCOME " + JsonSerializer.Serialize(new
        {
            group = session.Id,
            objective = session.ObjectiveKind.ToString(),
            phase = session.Phase,
            reason,
            taskStarted = session.TaskClock.HasStarted,
            taskRemainingSeconds = session.TaskClock.RemainingMilliseconds(GameLoop.GameLoopTime) / 1000,
            camp = session.Camp?.Id ?? string.Empty,
            target = session.Camp?.MonsterName ?? string.Empty,
            zone = session.Camp?.ZoneName ?? string.Empty,
            members = members.Select(member => new
            {
                name = member.Name,
                id = member.DatabaseID,
                role = session.PveRoles.TryGetValue(MemberKey(member), out BotPveGroupRole role)
                    ? BotPartyRoles.GroupRoleLabel(role) : string.Empty,
                alive = member.IsAlive,
                region = member.CurrentRegionID,
                x = member.X,
                y = member.Y,
                z = member.Z,
                activity = member.PersistentRecord?.Activity ?? string.Empty,
                progress = member.PersistentRecord?.ObjectiveProgress ?? string.Empty,
                deaths = member.PersistentRecord?.DeathCount ?? 0,
                recoveryCount = member.PersistentRecord?.RecoveryCount ?? 0
            }).ToArray()
        }));
        if (session.ObjectiveKind == eAutonomousObjectiveKind.GroupPve && session.Camp != null)
            AutonomousCampCompetition.ReleasePve(session.Camp.Id, session.Id);
        session.Group.DisbandGroup();
        foreach (GameBot member in members)
        {
            member.TempProperties.RemoveProperty(DisbandArrivedKey);
            ClearMetadata(member, true);
            if (session.ObjectiveKind == eAutonomousObjectiveKind.GroupPve && session.TaskClock.HasExpired(GameLoop.GameLoopTime))
                AutonomousObjectiveAssignments.MarkPveTaskCompleted(member);
            // Owner 2026-12-01: every PvE group exit forces a due training/unload/dye service;
            // RvR keeps the old behavior (handled inside BeginSoloAfterGroupTask).
            AutonomousObjectiveAssignments.BeginSoloAfterGroupTask(member, reason + "; choosing independent work");
        }
    }

    private static bool TryChooseRendezvous(GameBot leader, eAutonomousObjectiveKind objectiveKind, out Vector3 point,
        out string rendezvousName, out ushort rendezvousRegion) =>
        TryChooseRendezvous(leader, objectiveKind, out point, out rendezvousName, out rendezvousRegion, out _);

    private static bool TryChooseRendezvous(GameBot leader, eAutonomousObjectiveKind objectiveKind, out Vector3 point,
        out string rendezvousName, out ushort rendezvousRegion, out string failure)
    {
        point = default;
        rendezvousName = string.Empty;
        failure = string.Empty;
        rendezvousRegion = leader?.CurrentRegionID ?? 0;
        if (leader?.CurrentRegion == null)
        {
            failure = "the leader has no region";
            return false;
        }
        Vector3 current = new(leader.X, leader.Y, leader.Z);
        GameBot[] members = BotMembers(leader.Group);
        bool TryPoint(Region targetRegion, Vector3 anchor, out Vector3 chosen, bool fixedCenter = false)
        {
            var nav = PathfindingProvider.Instance;
            Zone zone = targetRegion?.GetZone((int)anchor.X, (int)anchor.Y);
            bool valid = fixedCenter
                ? AutonomousRendezvousNavigation.TryChooseFixedPoint(nav, zone, anchor, out chosen)
                : AutonomousRendezvousNavigation.TryChoosePoint(nav, zone, anchor, out chosen);
            if (!valid) return false;
            // Local exits on two polygons do not imply a path between them.
            // Test once while forming the party, not every AI turn. A roof or
            // disconnected platform must not trap eight bots in an impossible meetup.
            // Owner 2026-12-22: the leader proves it for the party, not each member.
            return PartyCanUseMeetup(nav, leader, members, targetRegion, zone, chosen);
        }

        if (objectiveKind == eAutonomousObjectiveKind.RvR &&
            AutonomousRvrStaging.TryGetNearestBorderKeep(leader, out AutonomousRvrStaging.BorderKeep borderKeep))
        {
            Region borderRegion = WorldMgr.GetRegion(borderKeep.RegionId);
            foreach (Vector3 anchor in AutonomousRvrStaging.CandidateAnchors(borderKeep, leader.DatabaseID, AutonomousRvrLogin.Pad(leader.Realm)))
            {
                if (!TryPoint(borderRegion, anchor, out point) || !AutonomousRvrStaging.IsConnectedToKeep(borderKeep, point))
                    continue;
                rendezvousName = borderKeep.Name;
                rendezvousRegion = borderKeep.RegionId;
                return true;
            }
            // Never silently turn a failed RvR border-keep projection into a
            // random PvE-town meetup. Formation will retry on a later pass.
            failure = $"no reachable meeting point around {borderKeep.Name}";
            return false;
        }

        // Never anchor a new Jordheim party to a leader waiting on the bank's
        // shelf. Keep the same floor/local-exit/member-corridor validation.
        if (leader.Realm == eRealm.Midgard && leader.CurrentRegionID == 101 &&
            TryPoint(leader.CurrentRegion, AutonomousRendezvousNavigation.JordheimMeetingPoint, out point, fixedCenter: true))
        {
            rendezvousName = "Jordheim";
            return true;
        }

        if (IsTownArea(leader) && TryPoint(leader.CurrentRegion, current, out point))
        {
            rendezvousName = TownName(leader);
            return true;
        }

        GameNPC[] safeTownNpcs = leader.CurrentRegion?.Objects.OfType<GameNPC>()
            .Where(npc => npc.ObjectState == GameObject.eObjectState.Active &&
                          npc is GameMerchant or GameTrainer or GameStableMaster &&
                          (npc.Realm == leader.Realm || npc.Realm == eRealm.None) && IsTownArea(npc))
            .Where(npc => Vector3.DistanceSquared(current, new(npc.X, npc.Y, npc.Z)) <= 30_000L * 30_000L)
            .OrderBy(npc => Vector3.DistanceSquared(current, new(npc.X, npc.Y, npc.Z)))
            .Take(4).ToArray() ?? [];
        foreach (GameNPC npc in safeTownNpcs)
        {
            if (!TryPoint(leader.CurrentRegion, new(npc.X, npc.Y, npc.Z), out point)) continue;
            rendezvousName = TownName(npc);
            return true;
        }

        // A capital is preferred when the group is already in its capital
        // region; otherwise avoid turning every local party into a cross-world
        // capital commute just to assemble.
        AutonomousStuckWatchdog.CapitalLocation capital = AutonomousStuckWatchdog.SafeCapitalFor(leader.Realm);
        if (capital.RegionId == leader.CurrentRegionID && TryPoint(leader.CurrentRegion,
                new(capital.X, capital.Y, capital.Z), out point))
        {
            rendezvousName = leader.CurrentRegion.Description;
            return true;
        }

        // Never form a party around an arbitrary wilderness point. A future
        // matchmaking pass can elect a leader near a real, level-local town.
        failure = "no safe meeting point in the leader's region";
        return false;
    }

    public enum PveCorpseDisposition { NotManaged, HoldForResurrection, ReleaseAndDisband, ReleaseAndRejoin }

    public static PveCorpseDisposition PveCorpseRecovery(GameBot deadBot)
    {
        Group corpseGroup = deadBot?.Group;
        if (corpseGroup == null || deadBot.IsAlive)
            return PveCorpseDisposition.NotManaged;
        if (AutonomousRealmRaid.GetView(corpseGroup) != null)
            return AutonomousRealmRaid.CorpseRecovery(deadBot);
        lock (Sync)
        {
            if (deadBot.Group != corpseGroup || !Sessions.TryGetValue(corpseGroup, out Session session) ||
                session.ObjectiveKind != eAutonomousObjectiveKind.GroupPve ||
                !session.TaskClock.HasStarted || IsAssemblyPhase(session.Phase))
                return PveCorpseDisposition.NotManaged;
            GameBot[] members = BotMembers(session.Group);
            // A nearby sister party in a realm raid can also defend or
            // resurrect this corpse. Combat elsewhere in the region must not
            // extend the corpse wait.
            GameBot[] support = AutonomousRealmRaid.GetView(corpseGroup) == null ? members :
                AutonomousRealmRaid.SupportMembers(deadBot).OfType<GameBot>().ToArray();
            GameBot[] rescuers = support.Where(member => member != deadBot &&
                member.ObjectState == GameObject.eObjectState.Active &&
                member.CurrentRegionID == deadBot.CurrentRegionID &&
                member.IsWithinRadius(deadBot, WorldMgr.VISIBILITY_DISTANCE)).ToArray();
            // Owner 2026-11-18: the same rule as the group's own fights (AutonomousGroupCombat): an aggro or an auto-attack with no real
            // blow counts for 60 seconds only. A survivor stuck on a monster it could not reach held every corpse of albion-40407e-241
            // for 53 minutes.
            long combatNow = GameLoop.GameLoopTime;
            bool combat = rescuers.Any(member => AutonomousGroupCombat.IsFighting(member, combatNow));
            long corpseKey = MemberKey(deadBot);
            if (combat)
            {
                session.CorpseCombatClearSince.Remove(corpseKey);
                return PveCorpseDisposition.HoldForResurrection;
            }
            int deaths = deadBot.PersistentRecord?.DeathCount ?? 0;
            if (!session.CorpseCombatClearSince.TryGetValue(corpseKey, out var wait) || wait.Deaths != deaths)
            {
                wait = (deaths, GameLoop.GameLoopTime);
                session.CorpseCombatClearSince[corpseKey] = wait;
            }
            bool potentialResurrection = rescuers.Any(member =>
                member.IsAlive && member.ResurrectionSpell != null);
            long waitMilliseconds = potentialResurrection ? 60_000 : 20_000;
            if (GameLoop.GameLoopTime - wait.SinceTick < waitMilliseconds)
                return PveCorpseDisposition.HoldForResurrection;
            long deadline = wait.SinceTick + waitMilliseconds;
            if (rescuers.Any(member => member.IsAlive && member.IsCasting &&
                    member.castingComponent.SpellHandler is { } cast && cast.Target == deadBot &&
                    cast.Spell.SpellType == eSpellType.Resurrect &&
                    BotGroupSupport.CanFinishResurrectionBeforeRelease(cast.CastStartTick, deadline,
                        GameLoop.GameLoopTime, cast.Spell.CastTime)))
                return PveCorpseDisposition.HoldForResurrection;
            string roleName = session.PveRoles.TryGetValue(MemberKey(deadBot), out BotPveGroupRole role)
                ? BotPartyRoles.GroupRoleLabel(role) : "unknown";
            string ResurrectorState(GameBot member)
            {
                Spell spell = member.ResurrectionSpell;
                int range = member.castingComponent?.CalculateSpellRange(spell) ?? 0;
                return $"{member.Name}:alive={member.IsAlive}:region={member.CurrentRegionID}:" +
                       $"distance={member.GetDistanceTo(deadBot)}:range={range}:mana={member.ManaPercent}:" +
                       $"casting={member.IsCasting}:interrupted={member.IsBeingInterruptedByOther}";
            }
            string message = $"AUTONOMOUS_GROUP_RESURRECTION_TIMEOUT group={session.Id} bot=\"{deadBot.Name}\" " +
                             $"role=\"{roleName}\" combatClearSeconds={waitMilliseconds / 1000} action=release-and-rejoin " +
                             $"corpse={deadBot.CurrentRegionID}:{deadBot.X},{deadBot.Y},{deadBot.Z} " +
                             $"resurrectors=\"{string.Join(";", members.Where(m => m.ResurrectionSpell != null).Select(ResurrectorState))}\"";
            bool anyLivingResurrector = members.Any(m => m.IsAlive &&
                m.ObjectState == GameObject.eObjectState.Active && m.ResurrectionSpell != null);
            bool actionableMiss = members.Any(m => m.IsAlive &&
                m.ObjectState == GameObject.eObjectState.Active && m.ResurrectionSpell is { } spell &&
                m.CurrentRegionID == deadBot.CurrentRegionID &&
                m.IsWithinRadius(deadBot, m.castingComponent?.CalculateSpellRange(spell) ?? 0) &&
                m.Mana >= m.PowerCost(spell) &&
                !m.IsCasting && !m.IsBeingInterruptedByOther &&
                !m.IsStunned && !m.IsMezzed && !m.IsSilenced);
            if (actionableMiss)
                Log.Warn(message);
            else if (anyLivingResurrector)
                Log.Info(message);
            // No living resurrector means the release is expected and there is
            // nothing to diagnose. The action below is unchanged in every case.
            // A missed resurrection is a member-recovery problem, not a party
            // wipe.  The dead bot releases to bind and uses its normal
            // return-to-party route while the surviving PvE roster continues.
            session.CorpseCombatClearSince.Remove(corpseKey);
            return PveCorpseDisposition.ReleaseAndRejoin;
        }
    }

    public static bool IsNamedRendezvousArea(AbstractArea area) =>
        area != null && area is not Area.BindArea &&
        !string.Equals(area.Description?.Trim(), "bind point", StringComparison.OrdinalIgnoreCase) &&
        AutonomousWorldBotController.IsIdleTownArea(area);

    private static bool IsTownArea(GameObject obj) => obj?.CurrentRegion?.IsCapitalCity == true ||
        NamedTownArea(obj) != null;

    private static string TownName(GameObject obj) => obj?.CurrentRegion?.IsCapitalCity == true
        ? obj.CurrentRegion.Description
        : NamedTownArea(obj)?.Description ?? obj?.CurrentZone?.Description ?? "reachable town";

    // CurrentAreas dereferences CurrentZone without a guard. A bot or town NPC
    // can lose its zone during a cross-region handoff on a different AI turn;
    // checking the zone snapshot avoids taking down group coordination.
    private static AbstractArea NamedTownArea(GameObject obj)
    {
        Zone zone = obj?.CurrentZone;
        return zone?.GetAreasOfSpot(obj.X, obj.Y, obj.Z)?
            .OfType<AbstractArea>().FirstOrDefault(IsNamedRendezvousArea);
    }

    /// <summary>The same reach as the watchdog's "no walkable mesh exists within 768 units" (AutonomousStuckWatchdog.PositionSnapRange).</summary>
    private const float OffMeshRange = 768f;

    /// <summary>
    /// The rendezvous of an RvR regroup is not off the mesh. Owner 2026-11-20: it is left where it is when the mesh is within 768 units of it
    /// (the watchdog's own definition of a bot off the mesh; a leader on a rampart or a slope is not). Only a point with no mesh that near is
    /// replaced by the nearest main ground within 800 units, and when there is none by the gate of the realm's border keep. True when it was moved
    /// to the keep. A zone with no mesh leaves it as it is.
    /// </summary>
    private static bool RendezvousGroundOrKeep(Session session, eRealm realm)
    {
        Region region = WorldMgr.GetRegion(session.RendezvousRegion);
        Zone zone = region?.GetZone((int)session.Rendezvous.X, (int)session.Rendezvous.Y);
        IPathfindingMgr nav = PathfindingProvider.Instance;
        if (zone == null || !nav.IsAvailable || !nav.HasNavmesh(zone))
            return false;
        Vector3 snapped = session.Rendezvous;
        if (nav.TrySnapToMesh(zone, ref snapped, OffMeshRange))
            return false;

        bool hasKeep = AutonomousRvrStaging.TryGetBorderKeepNear(realm, session.RendezvousRegion,
            new Vector2(session.Rendezvous.X, session.Rendezvous.Y), out AutonomousRvrStaging.BorderKeep keep) &&
            keep.RegionId == session.RendezvousRegion;
        Vector3? ground = AutonomousRvrRecovery.GroundedRendezvous(session.Rendezvous,
            point => nav.GetClosestPoint(zone, point, 96, 96, 192, nav.DefaultFilters),
            floor => OnMainGround(region, hasKeep, keep, floor));
        if (ground.HasValue)
        {
            session.Rendezvous = ground.Value;
            return false;
        }

        if (!AutonomousFrontierRelease.TryGateFront(realm, session.RendezvousRegion, out Point3D gate))
            return false;

        session.Rendezvous = new Vector3(gate.X, gate.Y, gate.Z);
        session.RendezvousName = "its border keep";
        session.RegroupAtKeep = true;
        return true;
    }

    /// <summary>Floors tried for a cut-off regroup point before the border keep (each may build the slots of the whole party).</summary>
    public const int CutOffRendezvousChecks = 4;

    /// <summary>
    /// Owner 2026-12-06: a regroup point on a patch of mesh cut off from the ground around it is moved. hibernia-06f74b-370 kept its
    /// point for 1 h 45 on such a patch in Breifine (396692,373628: "no ground between the center and the slot"); nobody could walk
    /// there, the members were teleported onto it among the enemy and the leader cycled on the way. The nearest floor around it on
    /// main ground where every slot can be built takes its place; with none, the gate of the realm's border keep, as for a point
    /// off the mesh (RendezvousGroundOrKeep).
    /// </summary>
    private static void MoveCutOffRendezvous(Session session, GameBot[] roster, eRealm realm)
    {
        Region region = WorldMgr.GetRegion(session.RendezvousRegion);
        Zone zone = region?.GetZone((int)session.Rendezvous.X, (int)session.Rendezvous.Y);
        IPathfindingMgr nav = PathfindingProvider.Instance;
        if (zone == null || !nav.IsAvailable || !nav.HasNavmesh(zone))
            return;
        Vector3 cutOff = session.Rendezvous;
        bool hasKeep = AutonomousRvrStaging.TryGetBorderKeepNear(realm, session.RendezvousRegion,
            new Vector2(cutOff.X, cutOff.Y), out AutonomousRvrStaging.BorderKeep keep) &&
            keep.RegionId == session.RendezvousRegion;
        Vector3? ground = AutonomousRvrRecovery.ConnectedRendezvous(cutOff,
            point => nav.GetClosestPoint(zone, point, 96, 96, 192, nav.DefaultFilters),
            floor =>
            {
                if (!OnMainGround(region, hasKeep, keep, floor))
                    return false;
                session.Rendezvous = floor;
                if (TryBuildRendezvousSlots(session, roster))
                    return true;
                session.Rendezvous = cutOff;
                return false;
            }, CutOffRendezvousChecks);
        if (ground.HasValue)
        {
            Log.Info($"RVR_RENDEZVOUS_CUT_OFF group={session.Id} region={session.RendezvousRegion} " +
                     $"from={(int)cutOff.X},{(int)cutOff.Y},{(int)cutOff.Z} to={(int)ground.Value.X},{(int)ground.Value.Y},{(int)ground.Value.Z} " +
                     $"moved=ground name=\"{session.RendezvousName}\"");
            return;
        }
        if (!AutonomousFrontierRelease.TryGateFront(realm, session.RendezvousRegion, out Point3D gate))
            return;
        session.Rendezvous = new Vector3(gate.X, gate.Y, gate.Z);
        session.RendezvousName = "its border keep";
        session.RegroupAtKeep = true;
        TryBuildRendezvousSlots(session, roster);
        Log.Info($"RVR_RENDEZVOUS_CUT_OFF group={session.Id} region={session.RendezvousRegion} " +
                 $"from={(int)cutOff.X},{(int)cutOff.Y},{(int)cutOff.Z} to={gate.X},{gate.Y},{gate.Z} moved=keep name=\"{session.RendezvousName}\"");
    }

    /// <summary>
    /// A floor is the zone's main ground, not a ledge cut off from it. In the zone of the border keep: the walk from the keep reaches it.
    /// In any other zone (Breifine, for Druim Ligen): the seam file's main area of that zone, by the road anchor nearest the floor (an
    /// estimate, as everywhere it is used); no road data or no main area leaves the floor accepted.
    /// </summary>
    private static bool OnMainGround(Region region, bool hasKeep, AutonomousRvrStaging.BorderKeep keep, Vector3 floor)
    {
        Zone floorZone = region.GetZone((int)floor.X, (int)floor.Y);
        if (floorZone == null)
            return false;
        if (hasKeep && floorZone == region.GetZone((int)keep.Position.X, (int)keep.Position.Y))
            return AutonomousRvrStaging.IsConnectedToKeep(keep, floor);
        int? area = AutonomousZoneRoads.AreaAt(floorZone, floor);
        int? main = AutonomousZoneSeams.MainArea(region.ID, floorZone.ID);
        return area == null || main == null || area == main;
    }

    /// <summary>Owner 2026-11-26: the border keep of the region the anchor is in (its own portal keep in a frontier), at the gate front.</summary>
    private static bool TrySetBorderKeepRendezvous(Session session, GameBot anchor)
    {
        if (anchor == null)
            return false;
        Vector3 point;
        ushort region;
        string name;
        // A frontier release point is exactly the realm's border keep (its portal keep) in that frontier; use it even when
        // the group stands inside a keep or a zone the frontier-zone list does not know.
        if (AutonomousFrontierRelease.TryPoint(anchor.Realm, anchor.CurrentRegionID, out region, out Point3D frontierGate))
        {
            point = new(frontierGate.X, frontierGate.Y, frontierGate.Z);
            name = AutonomousFrontierTransport.Destination(anchor.Realm, region)?.Location.Name ?? "its border keep";
        }
        else if (AutonomousRvrStaging.TryGetBorderKeepHere(anchor, out var keep))
        {
            region = keep.RegionId;
            point = keep.Position;
            name = keep.Name;
            if (AutonomousFrontierRelease.TryGateFront(anchor.Realm, region, out Point3D keepGate))
                point = new(keepGate.X, keepGate.Y, keepGate.Z);
        }
        else
            return false;
        session.Rendezvous = point;
        session.RendezvousRegion = region;
        session.RendezvousName = name;
        session.RegroupAtKeep = true;
        Log.Info($"RVR_RETURN_TO_BORDER_KEEP group={session.Id} keep=\"{name}\" region={region} " +
                 $"at={(int)point.X},{(int)point.Y},{(int)point.Z}");
        return true;
    }

    private static void ChooseRecoveryRendezvous(Session session, eRealm realm)
    {
        if (session.RecoveryRendezvousChosen) return;
        session.RecoveryRendezvousChosen = true;
        // RvR regrouping normally returns to the leader, a validated safe point, never a random town or bind. The
        // exception is the end of an event: ReturnToBorderKeep sends the whole party to the border keep of its region
        // before a new objective, even when nobody died.
        if (session.ObjectiveKind == eAutonomousObjectiveKind.RvR)
        {
            // Owner 2026-11-02: "per i membri di un gruppo il punto di raduno è sempre il leader"; "il leader
            // sceglie dove andare dopo che tutti i suoi membri sono in formazione (tranne quelli che hanno fatto
            // release)"; "ovviamente se qualcuno ha fatto release il leader lo va a prendere ... con tutto il gruppo
            // rimasto al seguito". So a casualty regroup converges on the leader's own position - never on a random
            // keep or the last meeting point, which is what sent a party that had just raised its casualties marching
            // forty thousand units to a teleporter pad while six members stood still. A casualty that really released
            // is fetched afterwards, by the leader, with the party behind it (ChooseRvrDestination).
            GameBot[] roster = BotMembers(session.Group);
            GameBot regroupLeader = ChooseLeader(session, roster) ?? roster.FirstOrDefault();
            bool BuildSlots(out string failureReason)
            {
                if (TryBuildRendezvousSlots(session, roster, out string failedMember, out failureReason))
                    return true;
                session.RendezvousSlots.Clear();
                // 2026-11-19: 51 failures in 3 hours, a different member each time: the reason says which check refused the slot.
                if (DiagnosticLog.Allow($"rendezvous-slots:{session.Id}", GameLoop.GameLoopTime, GroupDiagnosticWindowMilliseconds, out int suppressed))
                    Log.Info($"AUTONOMOUS_GROUP_RENDEZVOUS_SLOTS_FAILED group={session.Id} region={session.RendezvousRegion} " +
                             $"rendezvous={(int)session.Rendezvous.X},{(int)session.Rendezvous.Y},{(int)session.Rendezvous.Z} member=\"{failedMember}\" " +
                             $"reason=\"{failureReason}\" members={roster.Length}; the old slots are dropped" +
                             LogRateLimiter.SuppressedSuffix(suppressed));
                return false;
            }
            if (regroupLeader != null)
            {
                // Owner 2026-11-26: a finished RvR event returns the whole party to the border keep of its region, even when
                // nobody died. The leader is the anchor; the members follow it there and the released wait at the gate.
                if (session.ReturnToBorderKeep && TrySetBorderKeepRendezvous(session, regroupLeader))
                {
                    BuildSlots(out _);
                    return;
                }
                session.Rendezvous = new Vector3(regroupLeader.X, regroupLeader.Y, regroupLeader.Z);
                session.RendezvousRegion = regroupLeader.CurrentRegionID;
                session.RendezvousName = $"its leader {regroupLeader.Name}";
                // Owner 2026-11-12: a leader inside a keep of its realm (a keep just taken) does not hold the regroup there, near the lord:
                // the slots around it were disconnected for hours. The point is safe ground outside the main gate.
                bool atKeepGate = AutonomousKeepRegroupPoint.TryFor(regroupLeader, out Vector3 outsideGate, out string keepName);
                if (atKeepGate)
                {
                    session.Rendezvous = outsideGate;
                    session.RendezvousName = $"the gate of {keepName}";
                }
                // Owner 2026-11-20: a rendezvous is never off the mesh. A leader standing where no mesh exists within 768 units (a ledge in
                // Breifine, z 6995) made the regroup point there and the party tried for 20 minutes to reach it: the point moves to the nearest main
                // ground, and when there is none to the gate of the border keep, as when the leader releases.
                // The gate of a keep of the realm was validated by its own code and is left as it is.
                if (!atKeepGate && !session.RegroupAtKeep && RendezvousGroundOrKeep(session, realm))
                    Log.Info($"RVR_RENDEZVOUS_OFF_MESH group={session.Id} name=\"{session.RendezvousName}\" region={session.RendezvousRegion} " +
                             $"at={(int)session.Rendezvous.X},{(int)session.Rendezvous.Y},{(int)session.Rendezvous.Z} reason=\"no mesh within 768 units of the leader\"");
                // 2026-11-19 log: a regroup point whose slots could not be built left the slots of the earlier meeting in place, and the leader
                // walked toward them (hibernia-f14609-090 stood 4.5 hours between the two points, albion-f14609-214 for 1.5). The old slots
                // belong to another place: without them each member takes the formation point around the new one.
                if (!BuildSlots(out string slotFailure) && !atKeepGate && !session.RegroupAtKeep &&
                    slotFailure.StartsWith(AutonomousRendezvousNavigation.NoGroundFromCenter, StringComparison.Ordinal))
                    MoveCutOffRendezvous(session, roster, realm);
                return;
            }
            return;
        }
        // A casualty after a long camp trip should not send the whole party
        // back across the world to its first meetup. Prefer a validated safe
        // town near the largest living cluster; keep the original town as a
        // fallback when the present region has no reachable safe rendezvous.
        GameBot[] members = BotMembers(session.Group);
        GameBot anchor = members.Where(member => member.IsAlive)
            .OrderByDescending(member => members.Count(other => other.IsAlive &&
                other.CurrentRegionID == member.CurrentRegionID &&
                other.GetDistanceTo(member) <= CohesionRadius))
            .ThenBy(member => member.DatabaseID)
            .FirstOrDefault();
        if (anchor != null && TryChooseRendezvous(anchor, session.ObjectiveKind,
                out Vector3 nearby, out string nearbyName, out ushort nearbyRegion))
        {
            Vector3 previous = session.Rendezvous;
            string previousName = session.RendezvousName;
            ushort previousNearbyRegion = session.RendezvousRegion;
            session.Rendezvous = nearby;
            session.RendezvousName = nearbyName;
            session.RendezvousRegion = nearbyRegion;
            if (TryBuildRendezvousSlots(session, members))
                return;
            session.Rendezvous = previous;
            session.RendezvousName = previousName;
            session.RendezvousRegion = previousNearbyRegion;
            TryBuildRendezvousSlots(session, members);
        }

        Region region = WorldMgr.GetRegion(session.RendezvousRegion);
        if (region?.IsCapitalCity == true) return;
        Vector3 original = session.Rendezvous;
        GameNPC town = region?.Objects.OfType<GameNPC>()
            .Where(npc => npc.ObjectState == GameObject.eObjectState.Active &&
                npc is not GameBot && (npc.Realm == realm || npc.Realm == eRealm.None) && IsSafeArea(npc))
            .OrderBy(npc => Vector3.DistanceSquared(original, new(npc.X, npc.Y, npc.Z)))
            .FirstOrDefault();
        if (town != null && AutonomousRendezvousNavigation.TryChoosePoint(PathfindingProvider.Instance,
                town.CurrentZone, new(town.X, town.Y, town.Z), out Vector3 connected))
        {
            Vector3 previous = session.Rendezvous;
            session.Rendezvous = connected;
            if (TryBuildRendezvousSlots(session, BotMembers(session.Group)))
                return;
            session.Rendezvous = previous;
            TryBuildRendezvousSlots(session, BotMembers(session.Group));
        }
        AutonomousStuckWatchdog.CapitalLocation capital = AutonomousStuckWatchdog.SafeCapitalFor(realm);
        ushort previousRegion = session.RendezvousRegion;
        Vector3 previousPoint = session.Rendezvous;
        session.RendezvousRegion = capital.RegionId;
        session.Rendezvous = new(capital.X, capital.Y, capital.Z);
        if (!TryBuildRendezvousSlots(session, BotMembers(session.Group)))
        {
            session.RendezvousRegion = previousRegion;
            session.Rendezvous = previousPoint;
            TryBuildRendezvousSlots(session, BotMembers(session.Group));
        }
    }

    private static bool IsSafeArea(GameObject obj) => obj?.CurrentZone?.GetAreasOfSpot(obj)?
        .OfType<AbstractArea>()
        .Any(area => area.IsSafeArea || area is Area.BindArea) == true;

    private static Directive BuildDirective(Session session, GameBot[] members)
    {
        GameBot leader = ChooseLeader(session, members);
        GameBot puller = session.ObjectiveKind == eAutonomousObjectiveKind.RvR
            ? null
            : ChoosePuller(session, members);
        bool groupCombatActive = AutonomousGroupCombat.AnyHoldsGroup(members, leader, GameLoop.GameLoopTime);
        string goal = session.ObjectiveKind == eAutonomousObjectiveKind.RvR
            ? "Assemble, then roam frontier keeps, relic routes, and enemy realm forces"
            : session.Camp == null
            ? $"Assemble, then choose a shared level {(session.ObjectiveKind == eAutonomousObjectiveKind.GroupPve ? AutonomousGroupTargetPolicy.LevelWindow((int)Math.Round(members.Average(member => member.Level)), session.PreferredLevelBonus).Maximum : (int)Math.Round(members.Average(member => member.Level)) + session.PreferredLevelBonus)} target"
            : $"Group grind {session.Camp.MonsterName} (L{session.Camp.TargetLevel}) in {session.Camp.ZoneName}";
        string status = session.Phase switch
        {
            "Leader staging" => $"Leader {leader?.Name} is traveling to {session.RendezvousName}; members wait until the town position is established",
            "Meeting up" => $"Meeting leader {leader?.Name} in {session.RendezvousName} and forming the locked {session.LockedSize}-bot party",
            "Regrouping" => session.LeaderReadyForAssembly
                ? $"Re-forming around leader {leader?.Name}; shared task timer is still running"
                : $"Leader {leader?.Name} is establishing the regroup point; shared task timer is still running",
            "Choosing group target" => "Formation ready; leader is choosing group-difficulty content",
            "Traveling" => $"Traveling together to {session.Camp?.MonsterName}",
            "Grinding" => $"Grinding {session.Camp?.MonsterName} as a party",
            _ => session.Phase,
        };
        if (session.TaskClock.DeadlineTick.HasValue && AutonomousRealmRaid.GetView(session.Group) == null)
            status += $"; shared task ends {session.TaskClock.ExpiresUtc:HH:mm} UTC";
        return new(session.Id, session.Phase, goal, status, session.ObjectiveKind, leader, session.Rendezvous, session.Camp,
            members.Length, (int)Math.Round(members.Average(member => member.Level)), session.WipePenalty,
            session.PreferredLevelBonus, true)
        {
            RendezvousRegion = session.RendezvousRegion,
            LeaderName = leader?.Name ?? string.Empty,
            RendezvousName = session.RendezvousName,
            AvoidsFrontierCamps = session.AvoidsFrontierCamps,
            Puller = puller,
            LeaderReadyForAssembly = session.LeaderReadyForAssembly,
            Disbanding = session.Disbanding,
            GroupCombatActive = groupCombatActive,
            RecoveringBetweenPulls = session.RecoveringBetweenPulls
        };
    }

    /// <summary>
    /// Group camps are +3 to +bonus over the party level. A full eight keeps
    /// the +3..+10 roll; smaller parties keep the +3 floor with a lower top.
    /// </summary>
    public static int RollPreferredLevelBonus(int groupSize, Random random = null)
    {
        random ??= Random.Shared;
        int highest = groupSize >= 8 ? 10 : groupSize == 7 ? 8 : 6;
        return random.Next(3, highest + 1);
    }

    public const int MinimumPveFormationSize = 5;

    private static readonly BotPveGroupRole[] RequiredPveSlots =
    [
        BotPveGroupRole.Tank, BotPveGroupRole.Tank,
        BotPveGroupRole.Healer, BotPveGroupRole.Healer,
        BotPveGroupRole.Buffer,
        BotPveGroupRole.Attacker, BotPveGroupRole.Attacker, BotPveGroupRole.Attacker
    ];

    private const BotPveGroupRole T = BotPveGroupRole.Tank, H = BotPveGroupRole.Healer,
        B = BotPveGroupRole.Buffer, A = BotPveGroupRole.Attacker;

    /// <summary>
    /// Largest and most complete first, so the full eight is always tried before
    /// any smaller party. Every template keeps at least one tank, one healer and
    /// one attacker, which is what CanUsePveCombatRoster requires.
    /// </summary>
    private static readonly BotPveGroupRole[][] PveRosterTemplates =
    [
        RequiredPveSlots,
        [T, T, H, H, A, A, A], [T, T, H, B, A, A, A], [T, H, H, B, A, A, A],
        [T, T, H, H, A, A], [T, H, H, B, A, A], [T, T, H, B, A, A], [T, H, B, A, A, A], [T, T, H, A, A, A],
        [T, H, H, A, A], [T, T, H, A, A], [T, H, B, A, A], [T, H, A, A, A]
    ];

    /// <summary>How long a PvE group stays away from the camp where (or on the way to which) every member of it died.</summary>
    public const long WipedCampBenchMilliseconds = 30 * 60_000L;

    /// <summary>Pure rule: the camp is set aside once, when it exists and every member of the party died in the episode.</summary>
    public static bool ShouldBenchCampAfterWipe(bool alreadyRecorded, bool hasCamp, int members, int died) =>
        !alreadyRecorded && hasCamp && members > 0 && died >= members;

    public static bool LevelsCompatible(int first, int second) =>
        first >= 50 || second >= 50 ? first >= 50 && second >= 50 : Math.Abs(first - second) <= 5;

    public static bool CanRecruitPveMember(bool riding, bool returning, bool inCombat,
        bool attacking, bool hasAggro, int distanceFromLeader, int maximumDistance = MaximumPveRecruitmentDistance) =>
        !riding && !returning && !inCombat && !attacking && !hasAggro &&
        distanceFromLeader >= 0 && distanceFromLeader <= maximumDistance;

    /// <summary>How far from its leader a PvE group may recruit: 30,000 units at first, 30,000 more for each minute waited, none at all
    /// after ten minutes.</summary>
    public static int PveRecruitmentDistance(long waitedMilliseconds) =>
        waitedMilliseconds >= PveRecruitmentUnlimitedAfterMilliseconds
            ? int.MaxValue
            : MaximumPveRecruitmentDistance + (int)(PveRecruitmentGrowthPerMinute * Math.Max(0, waitedMilliseconds) / 60_000.0);

    /// <summary>How long the bot has held its current group objective without a party (the assignment's age).</summary>
    private static long PveQueueWaitMilliseconds(GameBot bot) =>
        DateTime.TryParse(bot.PersistentRecord?.ObjectiveAssignedUtc, null,
            System.Globalization.DateTimeStyles.RoundtripKind, out DateTime assigned)
            ? Math.Max(0, (long)(DateTime.UtcNow - assigned.ToUniversalTime()).TotalMilliseconds)
            : 0;

    private static bool TryBuildPveRoster(GameBot leader, GameBot[] candidates, out GameBot[] selected,
        out Dictionary<long, BotPveGroupRole> roles, int minimumSize = 8, int maximumSize = 8)
    {
        selected = [];
        roles = null;
        GameBot[] pool = candidates.Where(candidate => candidate?.CharacterClass != null)
            .OrderBy(_ => Random.Shared.Next()).ToArray();
        eCharacterClass[] poolClasses = pool.Select(candidate => (eCharacterClass)candidate.CharacterClass.ID).ToArray();
        if (!TryMatchPveRoster((eCharacterClass)leader.CharacterClass.ID, poolClasses, minimumSize, maximumSize,
                out BotPveGroupRole[] template, out int[] owners))
            return false;
        GameBot[] slotted = owners.Select(owner => owner < 0 ? leader : pool[owner]).ToArray();
        selected = slotted.Where(owner => owner != leader).ToArray();
        roles = new Dictionary<long, BotPveGroupRole>();
        for (int index = 0; index < slotted.Length; index++)
            roles[MemberKey(slotted[index])] = template[index];
        return true;
    }

    /// <summary>
    /// Fills the first template (largest first) whose size is allowed. owners
    /// holds a pool index per slot, or -1 for the leader.
    /// </summary>
    private static bool TryMatchPveRoster(eCharacterClass leader, eCharacterClass[] pool, int minimumSize,
        int maximumSize, out BotPveGroupRole[] template, out int[] owners)
    {
        foreach (BotPveGroupRole[] candidateTemplate in PveRosterTemplates)
        {
            if (candidateTemplate.Length < minimumSize || candidateTemplate.Length > maximumSize)
                continue;
            template = candidateTemplate;
            foreach (int leaderSlot in Enumerable.Range(0, template.Length)
                         .Where(index => BotPartyRoles.CanFill(leader, candidateTemplate[index]))
                         .OrderBy(_ => Random.Shared.Next()))
            {
                owners = Enumerable.Repeat(int.MinValue, template.Length).ToArray();
                owners[leaderSlot] = -1;
                for (int candidate = 0; candidate < pool.Length; candidate++)
                    TryMatchPveSlot(candidate, pool, template, owners, new bool[template.Length], leaderSlot);
                if (owners.All(owner => owner != int.MinValue))
                    return true;
            }
        }
        template = null;
        owners = null;
        return false;
    }

    private static bool TryAssignExactPveRoles(GameBot[] members, GameBot leader,
        out Dictionary<long, BotPveGroupRole> roles)
    {
        roles = null;
        if (members.Length < MinimumPveFormationSize || members.Length > 8 || leader == null)
            return false;
        return TryBuildPveRoster(leader, members.Where(member => member != leader).ToArray(), out GameBot[] selected,
                   out roles, members.Length, members.Length) &&
               selected.Length == members.Length - 1 && selected.All(members.Contains);
    }

    private static bool TryMatchPveSlot(int candidate, eCharacterClass[] pool, BotPveGroupRole[] template,
        int[] owners, bool[] visited, int reservedLeaderSlot)
    {
        for (int slot = 0; slot < template.Length; slot++)
        {
            if (slot == reservedLeaderSlot || visited[slot] || !BotPartyRoles.CanFill(pool[candidate], template[slot]))
                continue;
            visited[slot] = true;
            if (owners[slot] == int.MinValue ||
                TryMatchPveSlot(owners[slot], pool, template, owners, visited, reservedLeaderSlot))
            {
                owners[slot] = candidate;
                return true;
            }
        }
        return false;
    }

    /// <summary>Party size PvE formation would build from these classes (0 when none fits).</summary>
    public static int PveFormationSize(eCharacterClass leader, params eCharacterClass[] candidates) =>
        TryMatchPveRoster(leader, candidates, MinimumPveFormationSize, 8, out BotPveGroupRole[] template, out _)
            ? template.Length : 0;

    private static bool HasActivePveComposition(Session session, GameBot[] members) =>
        session != null && members != null &&
        CanUsePveCombatRoster(session.LockedSize, members.Length,
            members.Count(member => session.PveRoles.TryGetValue(MemberKey(member), out BotPveGroupRole role) && role == BotPveGroupRole.Tank),
            members.Count(member => session.PveRoles.TryGetValue(MemberKey(member), out BotPveGroupRole role) && role == BotPveGroupRole.Healer),
            members.Count(member => session.PveRoles.TryGetValue(MemberKey(member), out BotPveGroupRole role) && role == BotPveGroupRole.Attacker)) &&
        members.All(member => session.PveRoles.ContainsKey(MemberKey(member)));

    public static bool CanUsePveCombatRoster(int lockedSize, int activeSize,
        int tanks, int healers, int attackers) =>
        activeSize >= 3 && activeSize <= 8 && activeSize == lockedSize &&
        tanks > 0 && healers > 0 && attackers > 0;

    // Owner 2026-10-29: a Necromancer is never the puller unless the party can offer no one else, and a Cleric only
    // when no other class can pull.
    public static int PullerClassPenalty(GameBot member) => member.CharacterClass == null ? 0 :
        (eCharacterClass)member.CharacterClass.ID switch { eCharacterClass.Necromancer => 2, eCharacterClass.Cleric => 1, _ => 0 };

    private static GameBot ChooseLockedPvePuller(Session session, GameBot[] members)
    {
        if (AutonomousDefensivePull.UsesDefensivePull(true, members.Length, members.All(member => member.Level == 50)))
        {
            GameBot ranged = members.Where(AutonomousDefensivePull.HasRangedPull)
                .OrderBy(PullerClassPenalty)
                .ThenBy(member => session.PveRoles.TryGetValue(MemberKey(member), out BotPveGroupRole role)
                    ? role == BotPveGroupRole.Tank ? 0 : role == BotPveGroupRole.Healer ? 2 : 1 : 3)
                .ThenBy(MemberKey).FirstOrDefault();
            if (ranged != null) return ranged;
        }
        GameBot[] tanks = members.Where(member => session.PveRoles.TryGetValue(MemberKey(member), out BotPveGroupRole role) &&
                                                  role == BotPveGroupRole.Tank)
            .OrderBy(MemberKey)
            .ToArray();
        bool levelFiftyGroup = members.Length > 0 && members.All(member => member.Level == 50);
        int slot = PreferredPveTankSlot(tanks.Select(member => (int)member.Level).ToArray(), levelFiftyGroup);
        return slot >= 0 ? tanks[slot] : null;
    }

    public static bool UsesDefensivePullGroup(Group group)
    {
        lock (Sync)
            return TryGetSession(group, out Session session) &&
                AutonomousDefensivePull.UsesDefensivePull(session.ObjectiveKind == eAutonomousObjectiveKind.GroupPve,
                    group.MemberCount, BotMembers(group).All(member => member.Level == 50));
    }

    private static void LogNoShow(Session session, GameBot member, long now,
        string marker = "AUTONOMOUS_GROUP_NO_SHOW")
    {
        OfflineWorldBotRecord record = member.PersistentRecord;
        Log.Info(marker + " " + JsonSerializer.Serialize(new
        {
            group = session.Id, bot = member.Name, id = member.DatabaseID, level = member.Level, isAlive = member.IsAlive,
            className = member.ClassName, realm = GlobalConstants.RealmToName(member.Realm),
            assignedRole = session.PveRoles.TryGetValue(MemberKey(member), out BotPveGroupRole role)
                ? BotPartyRoles.GroupRoleLabel(role) : string.Empty,
            waitedSeconds = session.Attendance.WaitedMilliseconds(member.DatabaseID, now) / 1000,
            region = member.CurrentRegionID, x = member.X, y = member.Y, z = member.Z,
            rendezvousRegion = session.RendezvousRegion, rendezvousX = session.Rendezvous.X,
            rendezvousY = session.Rendezvous.Y, rendezvousZ = session.Rendezvous.Z,
            activity = record?.Activity, goal = record?.CurrentGoal, destination = record?.TravelDestination,
            routeStatus = record?.ObjectiveProgress, riding = member.IsOnStableMasterRoute,
            horseDestination = member.StableRouteDestination, deaths = record?.DeathCount,
            assignment = record?.ObjectiveAssignmentId, camp = record?.CurrentCampId,
            lastProgressUtc = record?.LastMeaningfulProgressUtc,
            // Owner 2026-11-03 (diagnostics only): arrival is judged against the member's own slot, not the rendezvous.
            // Run of 2026-11-03 06:15: two Albion members stood 100 units from the rendezvous in formation with their leader
            // for 20 minutes and were counted absent; these fields say how far the slot really was.
            phase = session.Phase, tight = RendezvousIsTight(session),
            hasSlot = session.RendezvousSlots.ContainsKey(MemberKey(member)),
            slotX = session.RendezvousSlots.TryGetValue(MemberKey(member), out Vector3 noShowSlot) ? noShowSlot.X : 0,
            slotY = session.RendezvousSlots.TryGetValue(MemberKey(member), out Vector3 noShowSlotY) ? noShowSlotY.Y : 0,
            distanceToSlot = session.RendezvousSlots.TryGetValue(MemberKey(member), out Vector3 noShowSlotD)
                ? (int)Vector3.Distance(new Vector3(member.X, member.Y, member.Z), noShowSlotD) : -1,
            distanceToRendezvous = member.CurrentRegionID == session.RendezvousRegion
                ? (int)Vector3.Distance(new Vector3(member.X, member.Y, member.Z), session.Rendezvous) : -1,
            leaderRegion = member.Group?.LivingLeader?.CurrentRegionID ?? 0,
            distanceToLeader = member.Group?.LivingLeader is GameBot noShowLeader && noShowLeader != member &&
                               noShowLeader.CurrentRegionID == member.CurrentRegionID ? (int)member.GetDistanceTo(noShowLeader) : -1,
            returningAfterRelease = member.IsReturningAfterRelease, waitingAtFrontierKeep = member.WaitingAtFrontierKeep
        }));
    }

    public static int MaximumAutonomousGrouped(int activePopulation) =>
        (int)Math.Floor(Math.Max(0, activePopulation) * 0.40);

    public static long RollGrindingLifetimeMilliseconds(Random random = null)
    {
        random ??= Random.Shared;
        return new AutonomousGroupTaskClock(eAutonomousObjectiveKind.GroupPve, random).DurationMilliseconds;
    }

    private static void WriteSessionMetadata(Session session, GameBot[] members)
    {
        Directive directive = BuildDirective(session, members);
        // A member's AI pulse must not serialize/save all eight members again
        // just because one second elapsed. Only real phase/arrival/clock changes
        // invalidate this small per-session cache.
        if (directive == session.PublishedDirective &&
            session.PublishedAttendanceRevision == session.Attendance.Revision &&
            session.PublishedDeadlineTick == session.TaskClock.DeadlineTick &&
            session.PublishedRemaining == session.TaskClock.PausedRemainingMilliseconds &&
            session.PublishedMembers.SequenceEqual(members))
            return;
        session.PublishedDirective = directive;
        session.PublishedMembers = members;
        session.PublishedAttendanceRevision = session.Attendance.Revision;
        session.PublishedDeadlineTick = session.TaskClock.DeadlineTick;
        session.PublishedRemaining = session.TaskClock.PausedRemainingMilliseconds;
        foreach (GameBot member in members)
        {
            if (member.PersistentRecord == null) continue;
            string expiry = session.TaskClock.IsPaused ? string.Empty : session.TaskClock.ExpiresUtc.ToString("O");
            member.PersistentRecord.ObjectiveExpiresUtc = expiry;
            // While running, serialize the fixed deadline, NOT the changing remaining
            // seconds. Paused remaining time and attendance only change on transitions.
            SetMetadata(member, directive.GroupId, directive.Phase, directive.SharedGoal, directive.Status,
                new StoredMetadata
                {
                    HasTaskClock = true,
                    TaskTimerPaused = session.TaskClock.IsPaused,
                    TaskRemainingMilliseconds = session.TaskClock.IsPaused ? session.TaskClock.PausedRemainingMilliseconds : 0,
                    TaskExpiresUtc = expiry,
                    MeetUpDeadlineUtc = session.Phase == "Leader staging"
                        ? session.LeaderStagingDeadlineUtc.ToString("O")
                        : session.Phase == "Meeting up"
                            ? session.Attendance.DeadlineUtc(member.DatabaseID)?.ToString("O") ?? string.Empty
                            : string.Empty,
                    LeaderName = directive.LeaderName,
                    RendezvousName = directive.RendezvousName,
                    PullerName = directive.Puller?.Name ?? string.Empty,
                    MemberRole = session.PveRoles.TryGetValue(MemberKey(member), out BotPveGroupRole role)
                        ? BotPartyRoles.GroupRoleLabel(role)
                        : string.Empty
                });
        }
    }

    private static void SetMetadata(GameBot bot, string id, string phase, string goal, string status, StoredMetadata metadata = null)
    {
        if (bot?.PersistentRecord == null)
            return;
        metadata ??= new StoredMetadata();
        metadata.GroupId = id;
        metadata.Phase = phase;
        metadata.SharedGoal = goal;
        metadata.Status = status;
        string value = MetadataPrefix + JsonSerializer.Serialize(metadata);
        if (bot.PersistentRecord.ItineraryJson == value)
            return;
        bot.PersistentRecord.ItineraryJson = value;
        bot.MarkAutonomousStateDirty();
        AutonomousBotStatusPersistence.QueueGroupMetadata(bot);
    }

    private static void ClearMetadata(GameBot bot, bool save)
    {
        if (bot?.PersistentRecord == null || !bot.PersistentRecord.ItineraryJson.StartsWith(MetadataPrefix, StringComparison.Ordinal))
            return;
        bot.PersistentRecord.ItineraryJson = string.Empty;
        bot.MarkAutonomousStateDirty();
        if (save)
            AutonomousBotStatusPersistence.QueueGroupMetadata(bot);
    }

    private static GameBot[] BotMembers(Group group) => group?.GetMembersInTheGroup()
        .OfType<GameBot>()
        .Where(bot => bot.IsAutonomousWorldBot && !bot.IsTemporaryGroupHelper && bot.ObjectState == GameObject.eObjectState.Active)
        .ToArray() ?? [];

    private static GameBot[] AllBotMembers(Group group) => group?.GetMembersInTheGroup()
        .OfType<GameBot>()
        .Where(bot => bot.IsAutonomousWorldBot && !bot.IsTemporaryGroupHelper)
        .ToArray() ?? [];

    private static GameBot ChooseLeader(Group group, GameBot[] members)
    {
        // Owner 2026-12-05: an operator is not the party leader while it works the engine.
        GameBot leader = members.FirstOrDefault(member => member == group?.LivingLeader &&
            member.IsAlive && !AutonomousSiegeJobs.IsSiegeOperator(member));
        if (leader != null) return leader;
        GameBot candidate = members.FirstOrDefault(member => member.IsAlive &&
            !AutonomousSiegeJobs.IsSiegeOperator(member));
        if (candidate != null) return candidate;
        return members.FirstOrDefault(member => member == group?.LivingLeader && member.IsAlive) ??
            members.FirstOrDefault(member => member.IsAlive) ?? members.FirstOrDefault();
    }

    /// <summary>
    /// Owner 2026-11-02: "se il capo muore il nuovo capo deve essere nella zona dove il capo muore, non al keep ad
    /// aspettare il recupero o da qualche altra parte". So the election reads the leader's death region: a candidate has
    /// to be alive, standing in that region, and not parked at a keep waiting for a pickup. When nobody qualifies the
    /// leader was the last alive of its zone - "se il capo è l'ultimo a morire rimane capo e fa release" - and it keeps
    /// the role through its own release.
    /// </summary>
    public static bool MaySucceedInZone(ushort deathRegion, ushort memberRegion, bool alive, bool waitingAtKeep) =>
        alive && !waitingAtKeep && (deathRegion == 0 || memberRegion == deathRegion);

    /// <summary>
    /// Where the fallen leader fell. A bot that is no longer alive may not have recorded its death yet (the election ran in the
    /// same second: run 2026-11-04 12:05, three NullReferenceExceptions), so its present position stands in until it has.
    /// </summary>
    public static Point3D DeathPoint(Point3D recorded, int x, int y, int z) => recorded ?? new Point3D(x, y, z);

    private static GameBot ChooseRvrSuccessor(Session session, GameBot[] members)
    {
        GameBot lost = session?.Leader;
        if (lost == null) return null;
        ushort region = lost.DeathRegionId;
        Point3D death = DeathPoint(lost.DeathLocation, lost.X, lost.Y, lost.Z);
        GameBot[] candidates = members
            .Where(member => member != lost && MaySucceedInZone(region, member.CurrentRegionID, member.IsAlive,
                member.WaitingAtFrontierKeep))
            .ToArray();
        return PickRvrSuccessor(candidates, member => AutonomousSiegeJobs.IsSiegeOperator(member),
            member => Vector3.DistanceSquared(new Vector3(member.X, member.Y, member.Z), new Vector3(death.X, death.Y, death.Z)),
            MemberKey);
    }

    /// <summary>
    /// Owner 2026-12-06: the successor is not a siege operator while a comrade who works no engine qualifies. The nearest living
    /// member to the leader's death was the operator at the wall: on Dun nGed (rvr-keep-103) the door stood at 16% when the
    /// leader of midgard-06f74b-321 fell, the role went to Finnununsten and then to Freidis, both left their engines ("group leader
    /// cannot operate a siege engine") and the siege was declared defended 16 minutes later. An operator still takes the role
    /// when it is the only one left, as in ChooseLeader. Among equals: the nearest to the death point, then the member key.
    /// </summary>
    public static T PickRvrSuccessor<T>(IEnumerable<T> candidates, Func<T, bool> siegeOperator, Func<T, float> distanceSquaredToDeath,
        Func<T, long> key) where T : class =>
        candidates?
            .OrderBy(candidate => siegeOperator(candidate) ? 1 : 0)
            .ThenBy(distanceSquaredToDeath)
            .ThenBy(key)
            .FirstOrDefault();

    /// <summary>True when the bot leads the RvR session of its party.</summary>
    public static bool IsRvrSessionLeader(GameBot bot)
    {
        if (bot?.Group == null)
            return false;
        lock (Sync)
            return TryGetSession(bot.Group, out Session session) &&
                   session.ObjectiveKind == eAutonomousObjectiveKind.RvR && session.Leader == bot;
    }

    /// <summary>
    /// Owner 2026-12-06: a stranded RvR leader is released as a fallen one (GameBot.RecoverStrandedAsRelease), so the
    /// succession of a death runs once it has been moved: the same picker (ChooseRvrSuccessor reads the stranded spot the bot
    /// recorded as its death point) and the same promotion. The bot is still alive, which is why the election of
    /// ChooseLeader would never start by itself. Null, and the bot keeps the role, when nobody qualifies.
    /// </summary>
    public static GameBot SucceedStrandedLeader(GameBot stranded)
    {
        if (stranded?.Group == null)
            return null;
        lock (Sync)
        {
            if (!TryGetSession(stranded.Group, out Session session) ||
                session.ObjectiveKind != eAutonomousObjectiveKind.RvR || session.Leader != stranded)
                return null;
            GameBot successor = ChooseRvrSuccessor(session, BotMembers(session.Group));
            if (successor != null)
                PromoteRvrLeader(session, successor);
            return successor;
        }
    }

    /// <summary>
    /// Owner 2026-11-03: the successor of a fallen RvR leader takes the role for good, with the orders of the lost leader: the
    /// session names it, and the group (which the controller reads through Group.LivingLeader) names it too. It stays leader
    /// whoever respawns; only its own death opens another election. With nobody to succeed, the fallen leader keeps the role.
    /// </summary>
    private static void PromoteRvrLeader(Session session, GameBot successor)
    {
        GameBot lost = session.Leader;
        Log.Info($"RVR_GROUP_LEADER_SUCCEEDED group={session.Id} from={lost?.Name} to={successor.Name} " +
                 $"objective={session.ObjectiveKind} phase={session.Phase}");
        if (lost != null)
        {
            int intent = lost.TempProperties.GetProperty<int>("RvrWarbandIntent", -1);
            if (intent >= 0)
                successor.TempProperties.SetProperty("RvrWarbandIntent", intent);
        }
        session.Leader = successor;
        if (session.Group != null && session.Group.LivingLeader != successor)
            session.Group.MakeLeader(successor);
    }

    /// <summary>
    /// Owner 2026-11-26: only a live bot that is the relic's current carrier may take the party over. A dead carrier,
    /// or a stale carry flag left behind by a lost relic, must not.
    /// </summary>
    public static bool IsLiveRelicCarrier(bool alive, bool carriesRelic, bool currentCarrier) =>
        alive && carriesRelic && currentCarrier;

    /// <summary>
    /// Owner 2026-11-25: the relic carrier is the party's leader. The group follows it, the carrier holds 600/300, and it
    /// stays leader after the relic is delivered or lost; only its death opens the normal succession.
    /// </summary>
    private static void PromoteRelicCarrier(Session session, GameBot[] members)
    {
        if (session?.ObjectiveKind != eAutonomousObjectiveKind.RvR || session.Group == null)
            return;
        GameBot carrier = members?.FirstOrDefault(member => member != null &&
            IsLiveRelicCarrier(member.IsAlive, GameRelic.IsPlayerCarryingRelic(member),
                member.TempProperties.GetProperty<GameRelic>(GameRelic.PLAYER_CARRY_RELIC_WEAK)?.CurrentCarrier == member));
        if (carrier == null)
            return;
        GameBot previous = session.Leader;
        if (previous != carrier)
        {
            Log.Info($"RVR_RELIC_CARRIER_LEADS group={session.Id} from=\"{previous?.Name}\" to=\"{carrier.Name}\" " +
                     $"objective={session.ObjectiveKind} phase={session.Phase}");
            if (previous != null)
            {
                int intent = previous.TempProperties.GetProperty<int>("RvrWarbandIntent", -1);
                if (intent >= 0)
                    carrier.TempProperties.SetProperty("RvrWarbandIntent", intent);
            }
            session.Leader = carrier;
        }
        if (session.Group.LivingLeader != carrier)
            session.Group.MakeLeader(carrier);
    }

    private static GameBot ChooseLeader(Session session, GameBot[] members)
    {
        if (session?.Leader != null && session.Leader.IsAlive && session.Leader.Group == session.Group &&
            members.Contains(session.Leader))
        {
            // Owner 2026-11-03: the group names the same leader as the session. If the hand-over to the group did not take
            // (the successor was not yet in the group when it was promoted) it is repeated here until it does.
            if (session.ObjectiveKind == eAutonomousObjectiveKind.RvR && session.Group != null &&
                session.Group.LivingLeader != session.Leader)
                session.Group.MakeLeader(session.Leader);
            return session.Leader;
        }

        GameBot replacement = session?.ObjectiveKind == eAutonomousObjectiveKind.RvR
            ? ChooseRvrSuccessor(session, members)
            : null;
        // Owner 2026-11-02: "quel choose leader non deve essere chiamato, semplicemente non si cerca un nuovo leader".
        // For an RvR task the picker above is the only law: when no living comrade stands in the zone where the leader
        // fell, nobody is promoted and the dead leader keeps the role to walk his own release - the DOL group election
        // would hand the task to a corpse or to a bot waiting at the keep, which is what happened to Linaallyn when she
        // died last at 21:40:03 and was named leader sixteen seconds later.
        if (session?.ObjectiveKind == eAutonomousObjectiveKind.RvR)
        {
            // Owner 2026-11-03: "la successione deve essere completa, il nuovo capo deve sostituire il vecchio in tutto, come
            // se fosse lui l'originale". The election used to be recomputed at every pulse and never stored, so the old
            // leader became leader again the moment it respawned at the keep, and the group (Group.LivingLeader) went on
            // naming a corpse: the successor neither planned nor fetched anybody.
            if (replacement != null && replacement != session.Leader)
                PromoteRvrLeader(session, replacement);
            return replacement ?? session?.Leader;
        }
        if (replacement == null)
            replacement = ChooseLeader(session?.Group, members);
        if (replacement == null)
            return session?.Leader ?? ChooseLeader(session?.Group, members);
        if (session != null)
        {
            // Owner 2026-11-02: "nel caso il bot leader muoia e faccia release allora deve essere nominato un nuovo bot
            // leader nel gruppo che eredita tutte le direttive del leader deceduto". The session carries the directives -
            // objective, camp and phase - so the successor takes them over with the pointer, and the frontier pin it
            // inherits in ChooseRvrDestination keeps it in the region the task was assigned to.
            if (session.Leader != null && replacement != null && session.Leader != replacement)
            {
                Log.Info($"RVR_GROUP_LEADER_SUCCEEDED group={session.Id} from={session.Leader.Name} " +
                         $"to={replacement.Name} objective={session.ObjectiveKind} phase={session.Phase}");
                // Owner 2026-11-02: "il nuovo capo rimane capo, il cambio di capo avviene solo quando un capo muore".
                // A member that once led never takes the role back; only the death of the leader opens an election.
                // The orders of the lost leader go with the role: the warband intent and the keep it was defending.
                int intent = session.Leader.TempProperties.GetProperty<int>("RvrWarbandIntent", -1);
                if (intent >= 0)
                    replacement.TempProperties.SetProperty("RvrWarbandIntent", intent);
            }
            session.Leader = replacement;
        }
        return replacement;
    }

    private static GameBot ChoosePuller(Session session, GameBot[] members)
    {
        if (AutonomousRealmRaid.GetView(session.Group) != null && session.Camp is { } camp)
        {
            var available = members.Where(b => b.IsAlive && !b.IsOnStableMasterRoute && b.CurrentRegionID == camp.RegionId).ToArray();
            var anchor = available.OrderBy(b => Vector3.DistanceSquared(new(b.X,b.Y,b.Z),new(camp.X,camp.Y,camp.Z))).FirstOrDefault();
            return available.Where(b => anchor != null && b.GetDistanceTo(anchor) <= 1100)
                .OrderBy(b => AutonomousDefensivePull.HasRangedPull(b) ? 0 : 1).ThenBy(MemberKey).FirstOrDefault();
        }
        if (session.ObjectiveKind == eAutonomousObjectiveKind.GroupPve)
        {
            if (session.Puller?.IsAlive == true && members.Contains(session.Puller))
                return session.Puller;
            session.Puller = ChooseLockedPvePuller(session, members);
            return session.Puller;
        }
        GameBot leader = ChooseLeader(session, members);
        GameBot[] ordered = members.Where(member => member.IsAlive)
            .OrderBy(member => member == leader ? 0 : 1)
            .ThenBy(MemberKey)
            .ToArray();
        int leaderIndex = Array.IndexOf(ordered, leader);
        int pullerIndex = PreferredPullerIndex(ordered.Select(member =>
            BotPartyRoles.For((eCharacterClass)member.CharacterClass.ID)).ToArray(), leaderIndex);
        return pullerIndex >= 0 ? ordered[pullerIndex] : leader;
    }

    private static long _nextBrokenSessionSweep;
    public const int BrokenSessionSweepMilliseconds = 500;

    private static void RemoveBrokenSessions()
    {
        foreach ((Group group, Session session) in Sessions.ToArray())
            RemoveBrokenSession(group, session);
    }

    private static void RemoveBrokenSession(Group group, Session session)
    {
        if (AutonomousRealmRaid.TryConsumeRelease(group, out string releaseReason))
        {
            FinishGroupTask(session, releaseReason);
            return;
        }
        GameBot[] members = BotMembers(group);
        bool requiredSize = AutonomousRealmRaid.GetView(group) != null || session.ObjectiveKind != eAutonomousObjectiveKind.GroupPve ||
                            HasViablePveComposition(session, members);
        if (members.Length >= 2 && requiredSize && members.All(member => member.Group == group) &&
            !group.GetMembersInTheGroup().Any(member => member is GamePlayer))
            return;
        FinishGroupTask(session, session.ObjectiveKind == eAutonomousObjectiveKind.GroupPve && !requiredSize
            ? "The PvE party lost its viable tank, healer, or attacker core"
            : members.Length < 2
            ? "Fewer than two active members remain; dissolving the orphaned party"
            : "The group roster is no longer valid");
    }
}
