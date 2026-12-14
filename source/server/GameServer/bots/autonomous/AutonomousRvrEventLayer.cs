using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using DOL.AI.Brain;
using DOL.GS.Keeps;

namespace DOL.GS;

/// <summary>
/// In-memory coordination for already-assigned RvR groups. A committed force
/// remains attached through travel, deaths, and regrouping until the objective
/// resolves or its four-hour battle window expires. This layer neither writes
/// objective tenure nor changes keeps, relics, damage, or
/// rewards.  It only tells existing groups where real world combat can happen.
/// </summary>
public static partial class AutonomousRvrEventLayer
{
    public const long BattleLifetimeMilliseconds = 4 * 60 * 60_000L;
    /// <summary>Time a marching relic army has to reach its keep (a keep siege has the usual hour).</summary>
    public const long RelicMarchMilliseconds = 2 * 60 * 60_000L;

    [DOL.GS.ServerProperties.ServerProperty("autonomous", "rvr_siege_staged_assault",
        "Keep sieges gather the attackers at a siege camp and assault together (34 present, or a viable force at the one-hour deadline) instead of each warband walking in alone.", true)]
    public static bool StagedAssault = true;
    public const long AttendanceFreshnessMilliseconds = 15_000;
    /// <summary>
    /// A bot siege ends as defended once its attackers, having reached the keep, have been gone from it for ten minutes
    /// (run 2026-10-07: Midgard was wiped at Caer Erasleigh and Albion at Blendrake Faste, yet both events held 55+
    /// defenders on post for the rest of a four-hour timer). A player's own attack keeps its defense rules.
    /// </summary>
    public const long RepelMilliseconds = 10 * 60_000;
    public const long StragglerTimeoutMilliseconds = 8 * 60_000L;
    /// <summary>Owner 2026-11-10: five minutes (it was twelve) before a keep can be the target of another siege.</summary>
    public const long TargetCooldownMilliseconds = 5 * 60_000;
    /// <summary>Owner 2026-11-29: a realm opens no automatic assault within ten minutes of another realm's opening, so the three
    /// realms do not start together (it was twenty).</summary>
    public const long OpenSpacingMilliseconds = 10 * 60_000;
    private static readonly Dictionary<eRealm, long> OpenedTicks = new();
    private static long _deferredLoggedFor;
    public const int OrdinaryAssaultCap = 40;
    public const int RelicAssaultCap = 240;
    /// <summary>Owner 2026-12-07 (C5c): only the robbed realm hunts a stolen relic, with as many bots as a relic raid's defenders.</summary>
    public static int RelicChaseCap => Math.Max(1, RaidProperties.RELIC_RAID_DEFENDERS);

    /// <summary>A relic chase ends at the latest this long after the theft.</summary>
    public const long RelicChaseMilliseconds = 2 * 60 * 60_000L;

    public enum Intent { Roam, HuntEnemy, AssaultKeep, AssaultRelicKeep, DefendEvent }

    /// <summary>
    /// Owner 2026-11-02: the menu the coordinator offers a leader when the force has no objective - join an assault,
    /// join a defense, join the relic, patrol (the zone is assigned by the coordinator), open a new assault. The leader
    /// picks one at random among those available.
    /// </summary>
    public enum Choice { Assault, Defense, Relic, Patrol, OpenAssault }

    /// <summary>
    /// Owner 2026-11-02: "più assalti insieme, metti il numero in una costante facilmente modificabile, per ora 1".
    /// How many assaults one realm may have running at the same time before "open an assault" leaves its menu.
    /// </summary>
    public const int MaximumAssaultsPerRealm = 1;

    public sealed record Force(string GroupId, eRealm Realm, int MemberCount, int AverageLevel, int HealerCount,
        bool CanSupplySiege = true, bool RoamingReserve = false, long[] MemberIds = null, int MinimumMemberLevel = 50);
    public sealed record LiveObjective(string Id, string Name, Intent Kind, eRealm OwningRealm, ushort RegionId,
        int X, int Y, int Z, bool IsRelicKeep, int EnemyCount, int FriendlyCount, int GuardStrength, int ClosedDoors,
        bool IsRelicCarrier = false, bool IsPortalKeep = false, bool UnderAttack = false);
    public sealed record Plan(Intent Intent, string TargetId, string Name, ushort RegionId, int X, int Y, int Z,
        bool IsSharedEvent, string Reason);

    private sealed class ActiveEvent
    {
        public required string TargetId;
        public required LiveObjective Target;
        public required eRealm AttackerRealm;
        public required eRealm DefenderRealm;
        // Owner 2026-12-01: the defense/third-realm patrol anchors are cached per event, not recomputed on every KeepPlan tick.
        // The stamp invalidates them when the roam-post revision or a door changes.
        public LiveObjective DefenderPatrol;
        public LiveObjective ThirdRealmPatrol;
        public long DefenderPatrolStamp;
        public long ThirdRealmPatrolStamp;
        // Owner 2026-12-02: first contact with the keep area, used to measure whether the defense actually arrives.
        public readonly HashSet<long> DefenderContacts = new();
        public readonly HashSet<long> ThirdRealmContacts = new();
        // Groups that were assigned at any point, including those later withdrawn after a wipe.
        public readonly Dictionary<string, int> DefendersEver = new(StringComparer.Ordinal);
        public readonly Dictionary<string, int> ThirdRealmEver = new(StringComparer.Ordinal);
        public long DefenderFirstContactTick, ThirdRealmFirstContactTick;
        public required bool RelicKeep;
        public required long ExpiresTick;
        public bool BattleStarted;
        public bool PreparationNoticeSent;
        public long CreatedTick;
        /// <summary>Owner 2026-11-01: opened as a conquest of a keep in another realm's frontier, not as a retake; the end of
        /// the attempt starts the realm's 30-60 minute gap before it may try another conquest.</summary>
        public bool Conquest;
        public bool AttackObserved;
        /// <summary>Started by a player or the test harness (ForceStart): joined first, and it takes the army of an
        /// automatic siege by the same realm that has not begun fighting yet.</summary>
        public bool Forced;
        public bool ThirdRealmIntervenes = Random.Shared.NextDouble() < RealmEventPolicy.ThirdRealmChance;
        /// <summary>Owner 2026-12-13: the defender cap rolled once for this bot keep siege (55% 16, 25% 24, 20% 32).</summary>
        public int KeepDefenderCap = RealmEventPolicy.RollKeepDefenders();
        /// <summary>The losing realm's one counterattack after a player took its keep (StartRetake).</summary>
        public bool Retake;
        public int RetakeCap;
        public long BattleStartedTick;
        /// <summary>Attackers gathered when the army marched (sizes the defense, DefenderCapFor).</summary>
        public int MarchedAttackers;
        /// <summary>Last time any attacker was present at the target after the battle began (RepelMilliseconds).</summary>
        public long AttackersLastSeenTick;
        public bool DefenseReaction;
        public DefenseScale DefenseScale;
        public long LastPressureTick;
        public string PlayerAccount;
        // Staged assault, first stage: the attacking warbands gather at their own border keep and
        // march together once enough are there (or at the muster deadline).
        public bool Marching = true;
        /// <summary>Owner 2026-12-05: after the border-keep march order the assigned groups are the only
        /// attackers; a new group waits for the next event instead of joining the column late.</summary>
        public bool RosterClosed;
        /// <summary>Owner 2026-12-07: the raid that owns this event (relic raid); null for every ordinary siege.</summary>
        public string RaidId;
        /// <summary>
        /// Owner 2026-12-09: the attackers that joined a raid's event as reinforcements. They are not in the raid's roster, so the
        /// raid core never released them: 17 of 30 groups stayed "Siege in progress" after the relic raid of 21:52, and those with a
        /// paused regroup (albion-979774-039, -155, -148) stood "Holding group formation" for 20 minutes.
        /// </summary>
        public readonly HashSet<string> RaidReinforcements = new(StringComparer.Ordinal);
        /// <summary>Groups at the raid muster at the last deadline: an extension needs a new arrival since then.</summary>
        public int RaidGroupsAtLastDeadline;
        /// <summary>Owner 2026-12-07 (C4d): the raid's current leg (a march or a muster at any point); null for the siege itself.</summary>
        public RaidLeg RaidLeg;
        public int RaidLegSequence;
        public long RaidLegArrivedTick;
        /// <summary>Owner 2026-12-13: a raid leg may hold at its point (the dragon raid's buff pause before entering the lair).</summary>
        public long RaidLegHoldUntilTick;
        /// <summary>Owner 2026-12-11 (dragon raid, C3): the raid's target is a boss, not a keep; its muster and first march come from the raid.</summary>
        public bool BossTarget;
        /// <summary>Owner 2026-12-11 (dragon raid, C3): where the raid's opening muster stands; null for the portal keep (relic raids, sieges).</summary>
        public ArmyMusterPoints.Site MusterSite;
        /// <summary>Owner 2026-12-11 (dragon raid, C3): the leg the army takes at its march order; a boss has no keep to march on.</summary>
        public RaidLeg MarchLeg;
        /// <summary>Owner 2026-12-07 (C4e, D-B c): the bot the raid sets at the head of its column (the relic carrier).</summary>
        public GameBot RaidArmyLeader;
        /// <summary>Owner 2026-12-07 (C5a): set when the raid ends in success, read by EndEvent for the raid slot's wait.</summary>
        public bool RaidSuccess;
        /// <summary>When the raid's army got its march order from the opening muster (the outbound march deadline runs from it).</summary>
        public long RaidMarchTick;
        public long MusterDeadlineTick;
        public bool MusterExtended;
        public int MusterExtensions;
        public readonly Dictionary<long, (string Force, long Tick, GameBot Bot, Vector3 Position)> Mustered = new();
        // The marching column: one leader walks the route, the mustered army keeps with it (run 17: armies that
        // walked 50,000+ units one by one lost half their strength to roaming enemies before the siege camp).
        public GameBot MarchLeader;
        // Owner 2026-11-25: the force whose group successor must take the march when the leader falls; cleared once
        // the successor is elected or the group has no live army member left.
        public string SuccessorForce;
        // The leader reports each turn it actually leads (TryMarchWithArmy); a leader held by something else (its
        // group's rendezvous, resting, shopping) is replaced, and set aside for a while.
        public long MarchLeaderSinceTick, MarchLeaderHeartbeatTick;
        public readonly Dictionary<long, long> StaleLeaders = new();
        // Last tick each marcher actually took a march turn (its group's own rendezvous can hold it instead).
        public readonly Dictionary<long, long> MarchTurns = new();
        public readonly Dictionary<long, (string Force, eRealm Realm, long Tick, GameBot Bot, Vector3 Position, ushort Region)> Present = new();
        public readonly Dictionary<string, int[]> Slots = new(StringComparer.Ordinal);
        // Owner 2026-12-08: each group's place on the muster spiral (0, 1, 2, ...), see ArmyMusterPoints.SpiralPost.
        public readonly Dictionary<string, int> MusterIndexes = new(StringComparer.Ordinal);
        public readonly Dictionary<long, (string Force, long ProgressTick, double BestDistance, Vector3 Position, ushort Region)> Travel = new();
        /// <summary>Next RVR_MUSTER_STATUS line (diagnostics only, once a minute while the army musters).</summary>
        public long NextMusterStatusTick;
        public readonly Dictionary<string, int> Attackers = new(StringComparer.Ordinal);
        /// <summary>The attacking groups in joining order (organizer first); bookkeeping and logs only (siege rework phase 1).</summary>
        public readonly AutonomousRvrCoalition Coalition = new();
        public readonly Dictionary<string, int> Defenders = new(StringComparer.Ordinal);
        public readonly Dictionary<string, int> ThirdRealm = new(StringComparer.Ordinal);
    }

    private static readonly object Sync = new();
    private static readonly Dictionary<string, ActiveEvent> Events = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, (long ExpiresTick, Dictionary<eRealm, Dictionary<string, int>> Participants)> CarrierEvents = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, LiveObjective> CarrierTargets = new(StringComparer.Ordinal);
    /// <summary>The region each relic chase began in: the carrier leaving it (through its portal) ends the chase.</summary>
    private static readonly Dictionary<string, ushort> ChaseRegions = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, long> Cooldowns = new(StringComparer.Ordinal);

    /// <summary>
    /// Owner 2026-11-01: a bot that finds no route to a keep (RVR_KEEP_ROUTE_FAILED) used to retry the same planning, almost a
    /// thousand navmesh queries, every 30-120 seconds for as long as the siege lasted. Now its force gives that keep up for this long
    /// and goes where the planner sends it next.
    /// </summary>
    public const long UnreachableAvoidMilliseconds = 20 * 60_000;
    private static readonly Dictionary<(string Force, string Target), long> Avoided = new();

    public static bool IsAvoided(string forceId, string targetId, long nowTick)
    {
        if (string.IsNullOrEmpty(forceId) || string.IsNullOrEmpty(targetId)) return false;
        lock (Sync)
            return Avoided.TryGetValue((forceId, targetId), out long until) && until > nowTick;
    }

    /// <summary>
    /// A member of <paramref name="forceId"/> found no route to <paramref name="targetId"/>: the force leaves that siege and does not
    /// choose the keep again for <see cref="UnreachableAvoidMilliseconds"/>. A rally left with no attackers ends at once, so that its
    /// realm may open another one.
    /// </summary>
    public static void ReportUnreachable(string forceId, string targetId, long nowTick)
    {
        if (string.IsNullOrWhiteSpace(forceId) || string.IsNullOrWhiteSpace(targetId)) return;
        lock (Sync)
        {
            if (Avoided.TryGetValue((forceId, targetId), out long known) && known > nowTick) return;
            Avoided[(forceId, targetId)] = nowTick + UnreachableAvoidMilliseconds;
            var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
            if (log.IsInfoEnabled) log.Info($"RVR_KEEP_UNREACHABLE force={forceId} target={targetId} avoidMinutes={UnreachableAvoidMilliseconds / 60_000}");
            if (!Events.TryGetValue(targetId, out ActiveEvent active)) return;
            bool attacker = active.Attackers.ContainsKey(forceId);
            bool participant = attacker || active.Defenders.ContainsKey(forceId) || active.ThirdRealm.ContainsKey(forceId);
            active.Attackers.Remove(forceId);
            active.Defenders.Remove(forceId);
            active.ThirdRealm.Remove(forceId);
            active.Slots.Remove(forceId);
            foreach (long id in active.Travel.Where(pair => pair.Value.Force == forceId).Select(pair => pair.Key).ToArray())
                active.Travel.Remove(id);
            foreach (long id in active.Present.Where(pair => pair.Value.Force == forceId).Select(pair => pair.Key).ToArray())
                active.Present.Remove(id);
            foreach (long id in active.Mustered.Where(pair => pair.Value.Force == forceId).Select(pair => pair.Key).ToArray())
                active.Mustered.Remove(id);
            SyncMarchLeaderFlag(active);
            // Owner 2026-11-22: a force removed here is no longer in the event, so EndEvent will not
            // release it when the keep falls. Queue its release now; otherwise the group keeps the
            // "Siege in progress" phase with an open regroup and holds forever.
            if (participant)
                ReleasedForces[forceId] = "Keep unreachable: the force leaves the siege";
            if (attacker && !active.BattleStarted && !active.Forced && active.Attackers.Count == 0)
                EndEvent(active, nowTick, "Rally failed: no attacker can reach the keep");
        }
    }
    private static readonly Dictionary<string, string> ReleasedForces = new(StringComparer.Ordinal);
    private static long _nextStragglerSweep;
    private static readonly HashSet<string> SelectedKeeps = new(StringComparer.Ordinal);

    public static bool ForceStart(LiveObjective target, eRealm attacker, long now, out string reason)
    {
        lock (Sync)
        {
            if (target == null || target.IsPortalKeep || target.IsRelicCarrier ||
                attacker is not (eRealm.Albion or eRealm.Midgard or eRealm.Hibernia) ||
                target.OwningRealm == attacker)
            { reason = "Choose an enemy capturable keep and an attacking realm."; return false; }
            if (Events.ContainsKey(target.Id) || OnCooldown(target.Id, now))
            { reason = "This objective already has an event or an active cooldown."; return false; }
            // A player may force as many sieges as they like (owner, 2026-10-07); the automatic
            // scheduler's one-attack-per-realm and start-chance limits never apply here.
            Events[target.Id] = new ActiveEvent
            {
                TargetId = target.Id, Target = target, AttackerRealm = attacker,
                DefenderRealm = target.OwningRealm, RelicKeep = target.IsRelicKeep, Forced = true,
                CreatedTick = now, ExpiresTick = now + RealmEventPolicy.RecruitmentMilliseconds
            };
            LogKeepDefenderCap(Events[target.Id], "forced");
            SupersedeAutomaticSieges(Events[target.Id], now);
            RealmEventNotices.Queue(target.Id, attacker, $"Warbands are marching on {Place(target.Name)}. Join the assault as you arrive!");
            RealmEventRecords.Begin(target.Id, target.Name, target.IsRelicKeep ? "Relic keep" : "Keep", GlobalConstants.RealmToName(attacker), "Forced continuous siege; defender: " + GlobalConstants.RealmToName(target.OwningRealm));
            // Staged assault: the attackers gather at their physical siege camp and the battle opens
            // when enough are there (or at the one-hour deadline with a viable force). Arriving one
            // at a time, attackers fed a defended keep piecemeal and no keep was ever taken.
            if (!StagedAssault)
                StartBattle(Events[target.Id], now, "forced assault opened; forces converge without formation staging");
            else
            {
                BeginMuster(Events[target.Id], now);
                RealmEventRecords.Progress(target.Id, "Rally", "Forced siege: attackers muster at their border keep, then march to the siege camp", 0, 0);
            }
            reason = "Assault opened. Reinforcements travel immediately; existing battles and roaming reserves are preserved.";
            return true;
        }
    }

    public static bool ResetCooldown(string id)
    {
        lock (Sync)
        {
            if (Events.ContainsKey(id) || CarrierEvents.ContainsKey(id)) return false;
            Cooldowns.Remove(id);
            return true;
        }
    }

    public static long CooldownRemaining(string id, long now)
    {
        lock (Sync) return Math.Max(0, Cooldowns.GetValueOrDefault(id) - now);
    }

    public static Dictionary<string, string> ForceTargets()
    {
        lock (Sync)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var e in Events.Values)
                foreach (string force in e.Attackers.Keys.Concat(e.Defenders.Keys).Concat(e.ThirdRealm.Keys))
                    result[force] = e.TargetId;
            foreach (var e in CarrierEvents)
                foreach (string force in e.Value.Participants.Values.SelectMany(p => p.Keys)) result[force] = e.Key;
            return result;
        }
    }

    public static double MajorAssaultWeight(int memberCount, int averageLevel)
    {
        double size = Math.Clamp((memberCount - 2d) / 6d, 0d, 1d);
        double level = Math.Clamp((averageLevel - 25d) / 25d, 0d, 1d);
        return Math.Clamp(size * 0.55d + level * 0.45d, 0d, 1d);
    }

    /// <summary>
    /// Event notices create an inclination, never conscription.  The ceiling
    /// deliberately leaves a roaming reserve even while an event has open
    /// capacity; a force that opened an assault is already recorded and is not
    /// evaluated by this gate again.
    /// </summary>
    public static bool ShouldJoinActiveEvent(Force force, int existingParticipants, int cap,
        bool relicImportance, bool defending, double roll)
    {
        if (force == null || cap <= 0 || existingParticipants + force.MemberCount > cap)
            return false;

        double forceStrength = MajorAssaultWeight(force.MemberCount, force.AverageLevel);
        double importance = relicImportance ? 0.33d : 0.19d;
        double defenderNeed = defending ? 0.12d : 0d;
        double attendance = Math.Clamp(existingParticipants / (double)cap, 0d, 1d);
        // Attendance raises the attraction so established rallies fill before
        // new forces scatter across sparse objectives. A roaming reserve still
        // remains outside the event system.
        double probability = Math.Clamp(0.18d + importance + defenderNeed + forceStrength * 0.20d + attendance * 0.36d,
            0.12d, 0.78d);
        return Math.Clamp(roll, 0d, 1d) < probability;
    }

    /// <summary>
    /// Owner 2026-11-02: the "open an assault" menu entry is only offered to a force that can carry a siege - at least
    /// four members, average level 50 and siege supplies. Kept as a predicate so the rule is testable now that the old
    /// ChooseIntent roll is gone.
    /// </summary>
    public static bool MayOpenAssault(Force force) =>
        force != null && force.MemberCount >= 4 && force.AverageLevel >= 50 && force.CanSupplySiege;

    /// <summary>Owner 2026-11-12: a bot on its own takes no part in an assault (attack or third realm), a defense or a relic escort: only a group formed beforehand.</summary>
    public static bool MayJoinEventAsForce(int memberCount) => memberCount >= AutonomousRvrCoalition.MinimumGroupMembers;

    public const double RelicSiegeShare = 0.12;

    // Concurrent sieges (one attack per realm, paced by the patrol lock and the conquest gap). Off in the legacy event-layer tests,
    // which document the one-siege-at-a-time ChooseIntent rules.
    public static bool SiegeScheduling = true;

    public static Plan ChooseOrJoin(Force force, IReadOnlyCollection<LiveObjective> objectives, long nowTick, double roll,
        PatrolPosition? where = null)
    {
        lock (Sync)
        {
            // Defensive boundary: protected hubs cannot become new events,
            // reinforcements or reserve patrols, even if a caller supplies one.
            bool patrolOver = SiegeScheduling && force != null && AutonomousRvrPatrolLock.Expired(force.GroupId, nowTick);
            Plan plan = ChooseCore(force, objectives?.Where(objective => !objective.IsPortalKeep).ToArray(), nowTick, roll, where);
            // Anything but a patrol (a defense, an assault, a hunt, nothing) interrupts it: the held point is forgotten.
            if (force?.GroupId != null && (plan == null || plan.Intent != Intent.Roam))
                PatrolHeld.Remove(force.GroupId);
            // Owner 2026-11-01: after its patrol (20 to 45 minutes) the force chose; an event ends the lock, a patrol renews it.
            if (patrolOver && plan != null)
                AutonomousRvrPatrolLock.ChoiceMade(force.GroupId, nowTick, plan.IsSharedEvent);
            // Owner 2026-11-01: a defense interrupts the patrol; the lock is released and a new thirty-minute patrol starts once
            // the defense is over.
            else if (SiegeScheduling &&
                     (plan?.Intent == Intent.DefendEvent ||
                      plan is { IsSharedEvent: true, Intent: Intent.AssaultKeep or Intent.AssaultRelicKeep }) &&
                     AutonomousRvrPatrolLock.Holds(force.GroupId, nowTick))
                AutonomousRvrPatrolLock.ChoiceMade(force.GroupId, nowTick, sharedEvent: true);
            if (force != null)
            {
                // Owner 2026-12-01: defense and the third realm are patrol plans (rvr-roam-), but they remain
                // participants of the event. Do not wipe that reservation just because the plan names the patrol anchor.
                bool defensePatrol = plan is { IsSharedEvent: true, Intent: Intent.DefendEvent } &&
                    plan.TargetId.StartsWith("rvr-roam-", StringComparison.Ordinal);
                if (plan?.IsSharedEvent == true && force.MemberIds != null && Events.TryGetValue(plan.TargetId, out var joined))
                    foreach (long id in force.MemberIds)
                        joined.Travel.TryAdd(id, (force.GroupId, nowTick, double.PositiveInfinity, default, 0));
                // A warband occupies exactly one event reservation, including
                // when switching from the siege to a moving relic carrier.
                if (!defensePatrol)
                {
                    foreach (ActiveEvent active in Events.Values.Where(active => active.TargetId != plan?.TargetId || plan?.IsSharedEvent != true))
                    {
                        active.Attackers.Remove(force.GroupId);
                        active.Defenders.Remove(force.GroupId);
                        active.ThirdRealm.Remove(force.GroupId);
                        active.Slots.Remove(force.GroupId);
                        SyncMarchLeaderFlag(active);
                    }
                    foreach (var entry in CarrierEvents.Where(entry => entry.Key != plan?.TargetId || plan?.IsSharedEvent != true))
                        foreach (var realm in entry.Value.Participants.Values) realm.Remove(force.GroupId);
                }
            }
            return plan;
        }
    }

    /// <summary>
    /// Owner 2026-11-01: joining the defense of an assault on one of the realm's own keeps. Shared by the menu choice and by
    /// a force still on patrol, which may break off to defend but not to attack.
    /// </summary>
    private static Plan JoinDefense(Force force, ActiveEvent active, long nowTick, double roll)
    {
        if (force?.Realm != active.DefenderRealm || force.AverageLevel < 50 || !MayJoinEventAsForce(force.MemberCount)) return null;
        bool canRespond = SiegeScheduling
            ? RealmEventPolicy.CanRespond(true, active.AttackObserved, active.BattleStarted, active.ThirdRealmIntervenes,
                nowTick - active.BattleStartedTick)
            : RealmEventPolicy.CanRecruitRealm(true, active.AttackObserved || active.BattleStarted,
                active.Attackers.Values.Sum(), active.Defenders.Values.Sum(), Capacity(active));
        if (!canRespond) return null;
        if (active.BattleStarted && !active.Defenders.ContainsKey(force.GroupId) &&
            !ShouldJoinActiveEvent(force, active.Defenders.Values.Sum(), Capacity(active), active.RelicKeep, true, roll))
            return null;
        LiveObjective patrol = DefensePatrolTarget(active, force.Realm);
        if (patrol == null) return null;
        if (!TryJoin(active.Defenders, force, DefenderCapFor(active))) return null;
        return ToPlan(Intent.DefendEvent, patrol, true,
            "Defending as a patrol around the keep; participation is capped.");
    }

    /// <summary>
    /// Owner 2026-12-02: the menu entry must select the matching role. A leader who chose Defense must not be
    /// handed an assault where its realm happens to be the attacker (and vice versa).
    /// </summary>
    public static bool ChoiceAllowsRole(Choice choice, eRealm forceRealm, eRealm attackerRealm) => choice switch
    {
        Choice.Assault => forceRealm == attackerRealm,
        Choice.Defense => forceRealm != attackerRealm,
        _ => true,
    };

    /// <summary>
    /// The force is inside its patrol lock. Owner 2026-11-10: a force with no patrol zone (every zone of its realm is full) has nothing
    /// to patrol, so the lock does not hold it: it may open or join assaults and defend at once.
    /// </summary>
    private static bool PatrolHolds(Force force, long nowTick) =>
        AutonomousRvrPatrolLock.Holds(force.GroupId, nowTick) &&
        !AutonomousRvrRoamZones.HasNoPatrol(force.GroupId, force.Realm, nowTick);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Key, long Tick)> LastMenuDraw = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string TargetId, long Tick)> LastPatrolPointLog = new();
    private const long PatrolPointLogMilliseconds = 10 * 60_000;
    private const long MenuDrawLogMilliseconds = 10 * 60_000;

    /// <summary>Where a caller stands, so a patrol point can be recognised as reached.</summary>
    public readonly record struct PatrolPosition(ushort RegionId, int X, int Y);

    /// <summary>
    /// Owner 2026-11-03: "tenere un punto di pattuglia finché il gruppo non lo raggiunge oppure finché non sono passati 25 minuti
    /// oppure finché la pattuglia non viene interrotta". The menu is drawn at every review (about a minute) and a patrol used to
    /// pick a new random point each time: the log of 11:24-11:29 showed parties changing point every minute and never arriving.
    /// </summary>
    public const long PatrolHoldMilliseconds = 25 * 60_000;
    /// <summary>The leader's arrival radius (the controller's CampArrivalRadius): only the living leader of a party plans, so it is
    /// the leader's position that is passed in. Ambush rectangle points use <see cref="AutonomousRvrAmbushAreas.ArrivalRadius"/>.</summary>
    public const int PatrolReachRadius = 1_250;
    /// <summary>An enemy-keep roam anchor: the leader must get within 500 units before it counts as reached
    /// (the controller uses the same radius for its rvr-roam- arrival check).</summary>
    public const int RvrRoamEnemyReachRadius = 500;
    /// <summary>An own-keep roam anchor sits 400 units outside the gate; 250 keeps the arrival ring outside it
    /// (the controller uses the same radius).</summary>
    public const int RvrRoamOwnReachRadius = 250;
    private static readonly Dictionary<string, (LiveObjective Target, long Since)> PatrolHeld = new();

    /// <summary>
    /// Owner 2026-11-03 (diagnostics only): what the leader's random menu gave a force. Owner 2026-12-02: only granted
    /// plans are written, at most once per force every ten minutes; refused draws filled the log.
    /// </summary>
    private static void LogMenuDraw(Force force, bool patrolLocked, List<Choice> tried, Plan plan)
    {
        // A bot on its own ("rvr-<id>") draws a menu of its own at every review; only real parties are worth a line.
        if (plan == null || force.GroupId.StartsWith("rvr-", StringComparison.Ordinal)) return;
        try
        {
            string drawn = string.Join(">", tried);
            string outcome = $"{plan.Intent}:{plan.TargetId}";
            string key = $"{patrolLocked}|{drawn}|{outcome}";
            long now = GameLoop.GameLoopTime;
            if (LastMenuDraw.TryGetValue(force.GroupId, out var last) &&
                (last.Key == key || now - last.Tick < MenuDrawLogMilliseconds)) return;
            LastMenuDraw[force.GroupId] = (key, now);
            var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
            if (log.IsInfoEnabled)
            {
                // The menu is shuffled and tried entry by entry until one can be granted: the entries before the last one
                // found nothing to do (no running event to join, no relic carrier...), they were not chosen.
                string granted = tried.Count == 0 ? "none" : tried[^1].ToString();
                string refused = tried.Count > 1 ? string.Join(">", tried.Take(tried.Count - 1)) : "none";
                log.Info($"RVR_MENU_DRAW force={force.GroupId} realm={force.Realm} members={force.MemberCount} locked={patrolLocked} " +
                         $"granted={granted} refusedBefore={refused} plan={outcome} events={Events.Values.Count(entry => !entry.DefenseReaction)}");
            }
        }
        catch { }
    }

    private static Plan ChooseCore(Force force, IReadOnlyCollection<LiveObjective> objectives, long nowTick, double roll,
        PatrolPosition? where = null)
    {
        if (force == null || string.IsNullOrWhiteSpace(force.GroupId) || force.Realm == eRealm.None || objectives == null)
            return null;

        lock (Sync)
        {
            Cleanup(nowTick, objectives);
            if (force.AverageLevel < 50 || force.MinimumMemberLevel < 50)
                return ReservePlan(force, objectives.Where(o => !o.IsRelicCarrier && o.Kind is not Intent.AssaultKeep and not Intent.AssaultRelicKeep).ToArray(),
                    nowTick, where);
            if (ReleasedForces.ContainsKey(force.GroupId)) return null;

            Plan committed = CommittedPlan(force, objectives);
            if (committed != null)
                return committed;

            // Owner 2026-11-01: a group begins with a patrol (owner 2026-11-10: 20 to 45 minutes, drawn for each) and patrols as long between one objective and
            // the next; the patrol may be broken to defend but never to attack, so an assault or a hunt waits for it to run out.
            // A player's attack or a forced siege (Forced, DefenseReaction) is not held back.
            bool patrolLocked = SiegeScheduling && !Events.Values.Any(entry => entry.Forced || entry.DefenseReaction) &&
                                PatrolHolds(force, nowTick);

            if (force.RoamingReserve)
                return ReservePlan(force, objectives, nowTick, where);

            // Owner 2026-11-02: the coordinator offers the leader this menu - join an assault, join a defense, join the
            // relic, patrol, open an assault - and the leader picks one at RANDOM among those available ("il capo sceglie
            // liberamente (che immagino significhi casualmente)"). The attempts are therefore shuffled instead of
            // priority-ordered: the first entry that can be granted wins. While the thirty-minute patrol holds, the menu
            // is reduced to defense, patrol and - owner 2026-11-03 - joining an assault that has not yet got its minimum
            // number of attackers (NeedsMinimumArmy): the patrol may be broken to defend or to bring an assault to its minimum.
            List<Choice> menu = patrolLocked
                ? [Choice.Defense, Choice.Assault, Choice.Patrol]
                : [Choice.Assault, Choice.Defense, Choice.Relic, Choice.OpenAssault, Choice.Patrol];
            List<Choice> tried = [];
            foreach (int attempt in Enumerable.Range(0, menu.Count).OrderBy(_ => Random.Shared.Next()).ToArray())
            {
                tried.Add(menu[attempt]);
                Plan granted = menu[attempt] switch
                {
                    Choice.Assault => JoinRunningEvent(Choice.Assault),
                    Choice.Defense => JoinRunningEvent(Choice.Defense),
                    Choice.Relic => JoinRelic(),
                    Choice.OpenAssault => OpenAssault(),
                    _ => ReservePlan(force, objectives, nowTick, where),
                };
                if (granted != null)
                {
                    LogMenuDraw(force, patrolLocked, tried, granted);
                    return granted;
                }
            }
            LogMenuDraw(force, patrolLocked, tried, null);
            return null;

            Plan JoinRelic()
            {
                LiveObjective carrier = objectives.FirstOrDefault(objective =>
                    objective.IsRelicCarrier && !OnCooldown(objective.Id, nowTick));
                if (carrier == null) return null;
                return TryJoinCarrier(carrier, force, nowTick, roll)
                    ? ToPlan(Intent.HuntEnemy, carrier, true, "Hunting the thief of our relic before it reaches its portal.")
                    : null;
            }

            Plan JoinRunningEvent(Choice choice)
            {
            // Any running event this realm may join: assault as attacker, defense as defender, contest as third realm.
            // Owner 2026-11-02: a player-forced siege keeps its precedence, the others are shuffled because the leader
            // picks one menu entry at random instead of following a fixed order.
            foreach (ActiveEvent active in Events.Values
                         .Where(active => !active.DefenseReaction)
                         .OrderByDescending(active => active.Forced)
                         .ThenBy(_ => Random.Shared.Next()))
            {
                LiveObjective target = objectives.FirstOrDefault(objective => objective.Id == active.TargetId);
                if (target == null)
                    continue;
                if (Avoided.TryGetValue((force.GroupId, active.TargetId), out long avoidUntil) && avoidUntil > nowTick) continue;
                if (!ChoiceAllowsRole(choice, force.Realm, active.AttackerRealm)) continue;
                if (!IsLatestDefenseFocus(active)) continue;
                if (target.UnderAttack) active.AttackObserved = true;
                // The attacking commitment raises the alarm before combat. Defenders
                // form next; the third realm joins after both primary forces exist.
                if (force.Realm != active.AttackerRealm && !(SiegeScheduling
                        ? RealmEventPolicy.CanRespond(force.Realm == active.DefenderRealm, active.AttackObserved,
                            active.BattleStarted, active.ThirdRealmIntervenes, nowTick - active.BattleStartedTick)
                        : RealmEventPolicy.CanRecruitRealm(force.Realm == active.DefenderRealm, active.AttackObserved || active.BattleStarted,
                            active.Attackers.Values.Sum(), active.Defenders.Values.Sum(), Capacity(active))))
                    continue;
                if (force.Realm == active.AttackerRealm)
                {
                    // Owner 2026-11-02: an assault is never assigned to a force still inside its thirty-minute patrol
                    // window: it would be counted at the rally and never walk there, which is what kept the night musters at
                    // 0-14 against 64 needed. A player-forced siege and a defense still interrupt the patrol.
                    // Owner 2026-11-03: "la pattuglia può essere interrotta per difendere o per raggiungere il numero minimo di
                    // attaccanti per far partire un assalto".
                    bool patrolFree = !SiegeScheduling || active.Forced || active.DefenseReaction ||
                        !PatrolHolds(force, nowTick) || NeedsMinimumArmy(active);
                    // Owner 2026-11-12: a bot on its own never joins an assault; only a group formed beforehand does.
                    if (patrolFree && force.AverageLevel >= 50 && MayJoinEventAsForce(force.MemberCount) &&
                        (!active.RosterClosed || active.Attackers.ContainsKey(force.GroupId)) &&
                        (!active.BattleStarted || active.Attackers.ContainsKey(force.GroupId) ||
                        ShouldJoinActiveEvent(force, active.Attackers.Values.Sum(), Capacity(active), active.RelicKeep, false, roll)) &&
                        TryJoin(active.Attackers, force, Capacity(active)))
                        return ToPlan(Intent: active.RelicKeep ? Intent.AssaultRelicKeep : Intent.AssaultKeep, target, true,
                            $"Choosing to rally to the active {(active.RelicKeep ? "relic-keep" : "keep")} assault; participation is capped.");
                    continue;
                }
                if (force.Realm == active.DefenderRealm)
                {
                    Plan defense = JoinDefense(force, active, nowTick, roll);
                    if (defense != null) return defense;
                    continue;
                }
                // The third realm patrols the same defense at 2,000 units from the gate; it never enters the keep.
                LiveObjective thirdPatrol = DefensePatrolTarget(active, force.Realm);
                if (thirdPatrol == null) continue;
                if (force.AverageLevel >= 50 && MayJoinEventAsForce(force.MemberCount) && (!active.BattleStarted || active.ThirdRealm.ContainsKey(force.GroupId) ||
                    ShouldJoinActiveEvent(force, active.ThirdRealm.Values.Sum(), Capacity(active), active.RelicKeep, false, roll)) &&
                    TryJoin(active.ThirdRealm, force, SiegeScheduling ? SiegeRealmCap(active, force.Realm) : Capacity(active)))
                    return ToPlan(Intent.DefendEvent, thirdPatrol, true,
                        "Third-realm patrol moving to the besieged keep under its own participation cap.");
            }
            return null;
            }

            Plan OpenAssault()
            {
            // Owner 2026-11-02: "più assalti insieme, metti il numero in una costante facilmente modificabile, per ora 1".
            // A realm opens no more than MaximumAssaultsPerRealm assaults at once; a running carrier also keeps its
            // forces in patrol instead of opening a second empty rally.
            if (CarrierEvents.Values.Any(chase => chase.Participants.ContainsKey(force.Realm)) || Events.Values.Count(active => !active.DefenseReaction &&
                    (!SiegeScheduling || active.AttackerRealm == force.Realm)) >= MaximumAssaultsPerRealm)
                return null;

            // Owner 2026-11-10: no automatic opening within OpenSpacingMilliseconds of another realm's opening.
            if (SiegeScheduling)
            {
                var recent = OpenedTicks.Where(pair => pair.Key != force.Realm && nowTick >= pair.Value && nowTick - pair.Value < OpenSpacingMilliseconds)
                    .OrderByDescending(pair => pair.Value).Cast<KeyValuePair<eRealm, long>?>().FirstOrDefault();
                if (recent is { } other)
                {
                    if (_deferredLoggedFor != other.Value)
                    {
                        _deferredLoggedFor = other.Value;
                        var deferredLog = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
                        if (deferredLog.IsInfoEnabled) deferredLog.Info($"RVR_OPEN_DEFERRED realm={force.Realm} openedBy={other.Key} " +
                            $"minutesLeft={(OpenSpacingMilliseconds - (nowTick - other.Value)) / 60_000}");
                    }
                    return null;
                }
            }

            bool siegeCapable = MayOpenAssault(force);
            // Owner 2026-10-31 (step 4 of the RvR plan): a capable force first retakes a normal keep of its own frontier that
            // another realm holds; with all of them held, and after the realm's 30-60 minute gap (drawn at the end of each attempt;
            // a retake waits for it too), it goes to conquer a normal keep in one of the other two frontiers
            // (AutonomousRvrCampaign). Owner 2026-11-29: relic keeps are not conquerable and are never automatic targets.
            LiveObjective assault = null;
            bool conquest = false;
            if (SiegeScheduling && siegeCapable)
            {
                LiveObjective[] assaultable = objectives.Where(objective =>
                    objective.Kind is Intent.AssaultKeep && !objective.IsRelicKeep &&
                    objective.OwningRealm != force.Realm && objective.OwningRealm != eRealm.None && !Events.ContainsKey(objective.Id) &&
                    !OnCooldown(objective.Id, nowTick) &&
                    !(Avoided.TryGetValue((force.GroupId, objective.Id), out long avoidedUntil) && avoidedUntil > nowTick)).ToArray();
                ushort home = AutonomousRvrCampaign.HomeRegion(force.Realm);
                bool homeLost = objectives.Any(objective => !objective.IsRelicKeep && objective.RegionId == home &&
                    objective.Kind is Intent.AssaultKeep && objective.OwningRealm != force.Realm && objective.OwningRealm != eRealm.None);
                assault = AutonomousRvrCampaign.SelectAssault(force.Realm, assaultable, homeLost,
                    AutonomousRvrCampaign.LastConquestTick(force.Realm), nowTick,
                    region => AutonomousRvrCampaign.EntryKeep(force.Realm, region), Random.Shared, out conquest,
                    AutonomousRvrCampaign.LastConquestRegionOf(force.Realm));
            }
            else if (!SiegeScheduling)
            {
                // Legacy scheduling: an assault is a plan on a normal keep without a realm-wide rally. The choice is still the
                // coordinator's and still random among the attackable keeps, so the menu behaves the same with or
                // without the event system.
                LiveObjective[] attackable = objectives.Where(objective =>
                        objective.Kind is Intent.AssaultKeep && !objective.IsRelicKeep &&
                        objective.OwningRealm != force.Realm && objective.OwningRealm != eRealm.None &&
                        !Events.ContainsKey(objective.Id) && !OnCooldown(objective.Id, nowTick)).ToArray();
                if (attackable.Length != 0)
                    assault = attackable[Random.Shared.Next(attackable.Length)];
            }
            // Owner 2026-11-02: this menu entry opens a keep assault and nothing else. Hunting an opposing force is no
            // longer a choice of its own - the group only meets enemies inside an event - so with no keep to attack the
            // entry is simply unavailable and another menu entry is tried.
            if (assault == null)
                return null;
            Intent intent = assault.IsRelicKeep ? Intent.AssaultRelicKeep : Intent.AssaultKeep;
            LiveObjective selected = assault;
            if (selected == null)
                return null;

            if (intent is Intent.AssaultKeep or Intent.AssaultRelicKeep)
            {
                ActiveEvent active = new()
                {
                    TargetId = selected.Id,
                    Target = selected,
                    AttackerRealm = force.Realm,
                    DefenderRealm = selected.OwningRealm,
                    RelicKeep = selected.IsRelicKeep,
                    Conquest = conquest,
                    ExpiresTick = nowTick + RealmEventPolicy.RecruitmentMilliseconds,
                    CreatedTick = nowTick,
                };
                active.Attackers[force.GroupId] = force.MemberCount;
                Events[selected.Id] = active;
                LogKeepDefenderCap(active, "automatic");
                OpenedTicks[force.Realm] = nowTick;
                RealmEventRecords.Begin(selected.Id, selected.Name, selected.IsRelicKeep ? "Relic keep" : "Keep", GlobalConstants.RealmToName(force.Realm), "Automatic continuous siege; defender: " + GlobalConstants.RealmToName(selected.OwningRealm));
                if (!StagedAssault)
                    StartBattle(active, nowTick, "automatic assault opened; each assigned bot converges without formation staging");
                else
                {
                    BeginMuster(active, nowTick);
                    RealmEventRecords.Progress(selected.Id, "Rally", "Automatic siege: attackers muster at their border keep, then march to the siege camp", force.MemberCount, 0);
                }
                RealmEventNotices.Queue(active.TargetId, force.Realm, StagedAssault
                    ? $"Warbands are gathering to assault {Place(selected.Name)}. Join them at the siege camp!"
                    : $"Warbands are marching on {Place(selected.Name)}. Reinforcements join the battle on arrival.");
                SelectedKeeps.Add(selected.Id);
                return ToPlan(intent, selected, true,
                    $"Opening a time-limited {(selected.IsRelicKeep ? "relic-keep" : "keep")} assault; same-realm warbands may rally and defenders may answer.");
            }
            return null;
            }
        }
    }

    private static Plan ToPlan(Intent Intent, LiveObjective target, bool shared, string reason) =>
        new(Intent, target.Id, target.Name, target.RegionId, target.X, target.Y, target.Z, shared, reason);

    /// <summary>
    /// Owner 2026-12-01: defense and the third realm are patrols at the keep, not fixed posts. The plan keeps the
    /// DefendEvent marker (teleporter priority and announcements) but points at the existing rvr-roam- anchor: 400
    /// units outside an own gate and 2,000 outside for the third realm. The target is cached for the event's life unless
    /// the roam-post revision or a keep door changes, so an old plan is recomputed instead of pinning the group.
    /// </summary>
    private static LiveObjective DefensePatrolTarget(ActiveEvent active, eRealm realm)
    {
        bool defender = realm == active.DefenderRealm;
        LiveObjective cached = defender ? active.DefenderPatrol : active.ThirdRealmPatrol;
        long cachedStamp = defender ? active.DefenderPatrolStamp : active.ThirdRealmPatrolStamp;
        AbstractGameKeep keep = FindKeep(active.Target);
        long stamp = AutonomousRvrApproach.RoamPostStamp(keep);
        // A cached plan survives normal KeepPlan ticks, but not a changed floor selection or keep door state.
        if (cached != null && ((stamp == 0 && cachedStamp == 0) || (stamp != 0 && cachedStamp == stamp)))
            return cached;

        LiveObjective patrol = BuildDefensePatrolTarget(active.Target, realm, keep);
        if (defender)
        {
            active.DefenderPatrol = patrol;
            active.DefenderPatrolStamp = patrol == null ? 0 : stamp;
        }
        else
        {
            active.ThirdRealmPatrol = patrol;
            active.ThirdRealmPatrolStamp = patrol == null ? 0 : stamp;
        }
        return patrol;
    }

    private static AbstractGameKeep FindKeep(LiveObjective target)
    {
        int keepId = KeepIdFromObjective(target.Id);
        if (keepId <= 0 || GameServer.KeepManager == null) return null;
        return GameServer.KeepManager.GetKeepsOfRegion(target.RegionId)
            .FirstOrDefault(candidate => candidate.KeepID == keepId);
    }

    private static LiveObjective BuildDefensePatrolTarget(LiveObjective target, eRealm realm, AbstractGameKeep keep)
    {
        int keepId = KeepIdFromObjective(target.Id);
        // Synthetic objectives in the event tests have no keep row; they only exercise the plan wiring.
        if (keepId <= 0) return target with { Id = $"rvr-roam-{target.Id}", Kind = Intent.Roam };
        if (keep == null) return null;
        bool own = realm == keep.Realm;
        Vector3 post = new(target.X, target.Y, target.Z);
        bool found = own
            ? AutonomousRvrApproach.TryOwnRoamPost(keep, out post)
            : AutonomousRvrApproach.TryRoamStandoff(keep, AutonomousRvrApproach.ThirdRealmGateStandoff, out post);
        if (!found && own)
            post = new(target.X, target.Y, target.Z);
        // The third realm must never be anchored at the keep centre or at a raw gate-height point. If the gate line has
        // no connected floor, try the eight directions with the same checks; if there is none, it gets no plan at all.
        if (!found && !own)
            found = AutonomousRvrApproach.TryRoamStandoffFallback(keep, AutonomousRvrApproach.ThirdRealmGateStandoff, out post);
        if (!found && !own) return null;
        // An own keep may fall back to the centre: it is the defended keep, not the third realm's entry.
        return target with { Id = $"rvr-roam-{keepId}", Kind = Intent.Roam, X = (int)post.X, Y = (int)post.Y, Z = (int)post.Z };
    }

    private static int KeepIdFromObjective(string id) =>
        id != null && id.StartsWith("rvr-keep-", StringComparison.Ordinal) &&
        int.TryParse(id.AsSpan("rvr-keep-".Length), out int keepId) ? keepId : 0;

    /// <summary>
    /// Owner 2026-10-31 (step 3 of the RvR plan): a force patrols the zone it was given (Emain Macha, Odin's Gate or Hadrian's Wall,
    /// at most three groups of a realm per zone, AutonomousRvrRoamZones.PatrolZoneFor: the portal-keep zones first,
    /// then the zones that border them, then the other frontier zones). Owner 2026-11-08: a force without a zone has no patrol and stays
    /// free for sieges, defenses and the other RvR work.
    /// </summary>
    private static LiveObjective PickPatrol(Force force, IEnumerable<LiveObjective> objectives, LiveObjective previous = null)
    {
        LiveObjective[] patrols = objectives.Where(objective => objective.Kind == Intent.Roam).ToArray();
        long now = GameLoop.GameLoopTime;
        // Owner 2026-11-04: the next point is at least AutonomousRvrPatrolSpacing.MinimumDistance from the previous one, if possible.
        Func<LiveObjective, double> fromPrevious = previous == null ? null : candidate =>
            AutonomousRvrPatrolSpacing.Distance(previous.RegionId, previous.X, previous.Y, candidate.RegionId, candidate.X, candidate.Y);
        // Owner 2026-11-25: a point of an ambush rectangle belongs to the rectangle its bot was given, not to a frontier zone: the zone
        // rule does not apply to it. Nor does the 10,000 spacing: a rectangle is about 5,000 by 8,000, so no point is that far from
        // another and the bot would always go to the farthest one, back and forth between two corners; it takes any point at least
        // AutonomousRvrAmbushAreas.MinimumPointSpacing from the last one, at random.
        LiveObjective[] eligible = patrols.Where(objective => AutonomousRvrAmbushAreas.IsAmbushPoint(objective.Id) ||
            AutonomousRvrRoamZones.IsPatrolPoint(force.GroupId, force.Realm, now,
                objective.RegionId, objective.X, objective.Y)).ToArray();
        double? spacing = eligible.Length > 0 && eligible.All(objective => AutonomousRvrAmbushAreas.IsAmbushPoint(objective.Id))
            ? AutonomousRvrAmbushAreas.MinimumPointSpacing : null;
        return AutonomousRvrPatrolSpacing.Choose(eligible, fromPrevious, minimumDistance: spacing);
    }

    private static Plan ReservePlan(Force force, IReadOnlyCollection<LiveObjective> objectives, long nowTick,
        PatrolPosition? where)
    {
        // Owner 2026-11-03: the patrol point is held until the force reaches it, twenty-five minutes pass, or the patrol is
        // interrupted (ChooseOrJoin forgets the point when the plan is anything but a patrol). Called under Sync.
        // With no patrol on offer (no zone under the limit, or no point in it) the menu entry gives nothing, whatever point was
        // held. Owner 2026-11-08: hunting an opposing force is gone for good; only the relic carrier is still intercepted.
        PatrolHeld.TryGetValue(force.GroupId, out var previousPoint);
        LiveObjective fresh = PickPatrol(force, objectives, previousPoint.Target);
        if (fresh == null)
        {
            PatrolHeld.Remove(force.GroupId);
            return null;
        }
        LiveObjective target = null;
        long since = nowTick;
        string why = "first"; // first point, or the previous one was forgotten by an interruption
        string previous = "none";
        long heldSeconds = 0;
        long distance = -1;
        if (PatrolHeld.TryGetValue(force.GroupId, out var held))
        {
            previous = held.Target.Id;
            heldSeconds = Math.Max(0, nowTick - held.Since) / 1000;
            if (where is { } at && at.RegionId == held.Target.RegionId)
                distance = (long)Math.Sqrt((double)(at.X - held.Target.X) * (at.X - held.Target.X) +
                                           (double)(at.Y - held.Target.Y) * (at.Y - held.Target.Y));
            int reachRadius = held.Target.Id.StartsWith("rvr-roam-", StringComparison.Ordinal)
                ? (held.Target.OwningRealm == force.Realm ? RvrRoamOwnReachRadius : RvrRoamEnemyReachRadius)
                : AutonomousRvrAmbushAreas.IsAmbushPoint(held.Target.Id)
                    ? AutonomousRvrAmbushAreas.ArrivalRadius
                    : PatrolReachRadius;
            bool reached = distance >= 0 && distance <= reachRadius;
            if (!reached && nowTick >= held.Since && nowTick - held.Since < PatrolHoldMilliseconds)
            {
                target = held.Target;
                since = held.Since;
                why = "kept";
            }
            else
                why = reached ? "reached" : "expired";
        }
        target ??= fresh;
        // Owner 2026-11-03 (diagnostics only): one line when a party's patrol point changes, with why. Owner 2026-12-02:
        // at most once per force every ten minutes; per-point lines filled the log. A bot on its own ("rvr-<id>") is not worth a line.
        if (why != "kept" && !force.GroupId.StartsWith("rvr-", StringComparison.Ordinal) &&
            (!LastPatrolPointLog.TryGetValue(force.GroupId, out var lastPatrol) ||
             nowTick - lastPatrol.Tick >= PatrolPointLogMilliseconds))
        {
            LastPatrolPointLog[force.GroupId] = (target.Id, nowTick);
            try
            {
                var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
                if (log.IsInfoEnabled)
                    log.Info($"RVR_PATROL_POINT force={force.GroupId} realm={force.Realm} reason={why} previous={previous} " +
                             $"heldSeconds={heldSeconds} leaderDistanceToPrevious={distance} next={target.Id} region={target.RegionId}");
            }
            catch { }
        }
        if (target.Kind == Intent.Roam)
            PatrolHeld[force.GroupId] = (target, since);
        else
            PatrolHeld.Remove(force.GroupId);
        return ToPlan(Intent.Roam, target, false,
            "Keeping a deliberate roaming reserve instead of automatically joining the active event.");
    }

    /// <summary>
    /// Each realm's share of a bot siege. Run 2026-10-07: battle reinforcements filled defenders and the third realm to
    /// the attacker cap (64 each), so armies that marched with 33-34 met 54-56 defenders plus the keep's guards and every
    /// siege failed. Keep sieges use their per-siege rolled 16/24/32-defender cap; relic defenders answer the army that
    /// actually marched (DefenseRatio of it, at least 8). The third realm keeps its own cap.
    /// </summary>
    private static int SiegeRealmCap(ActiveEvent active, eRealm realm)
    {
        if (active.DefenseReaction)
            return realm == active.AttackerRealm ? Capacity(active)
                : ResponseCap(realm == active.DefenderRealm, active.DefenseScale);

        if (realm == active.AttackerRealm) return Capacity(active);
        // Owner 2026-12-07 (C8): a relic raid's siege takes the raid's own numbers for the defenders and the third realm.
        if (active.RaidId != null)
            return RaidRealmCap(realm == active.DefenderRealm, RaidProperties.RELIC_RAID_DEFENDERS, RaidProperties.RELIC_RAID_THIRD_REALM);
        if (realm == active.DefenderRealm) return DefenderCapFor(active);
        return SiegeScheduling ? RealmEventPolicy.ThirdRealmCap(active.RelicKeep) : Capacity(active);
    }

    /// <summary>The cap of a relic raid's defenders or third realm (relic_raid_defenders / relic_raid_third_realm); 0 keeps a realm out. Pure.</summary>
    public static int RaidRealmCap(bool defender, int defenders, int thirdRealm) => Math.Max(0, defender ? defenders : thirdRealm);

    private static int DefenderCapFor(ActiveEvent active)
    {
        if (!SiegeScheduling) return Capacity(active);
        if (active.DefenseReaction) return ResponseCap(true, active.DefenseScale);
        // Owner 2026-12-07: a relic raid's siege takes relic_raid_defenders on every join path, not only the defense redirect.
        if (active.RaidId != null)
            return RaidRealmCap(true, RaidProperties.RELIC_RAID_DEFENDERS, RaidProperties.RELIC_RAID_THIRD_REALM);

        int cap = RealmEventPolicy.DefenderCap(active.RelicKeep, active.KeepDefenderCap);

        // Owner 2026-12-03: bot keep assaults now draw their full defender cap
        // instead of being scaled down to half of the marched attackers (which
        // stopped at 20 for a full 40-attacker army). Relic keeps keep the
        // existing attacker-ratio rule. Owner 2026-12-06: the cap is rolled once
        // per siege (55% 16, 25% 24, 20% 32).
        if (!active.RelicKeep)
            return cap;

        return active.MarchedAttackers <= 0 ? cap
            : Math.Clamp((int)Math.Round(active.MarchedAttackers * Math.Clamp(RealmEventPolicy.DefenseRatio, 0.25, 2.0)), 8, cap);
    }

    private static int Capacity(ActiveEvent active) =>
        Capacity(active.BossTarget, active.DefenseReaction, active.Retake, active.RetakeCap, active.RelicKeep);

    /// <summary>
    /// The attacker posts of an event. Owner 2026-12-12: a raid on a boss has the relic raid's 240 posts. It took the keep cap of
    /// 40 (it is no relic keep), so of the first dragon raid's ten groups only five got a block of eight; the other five got no
    /// slot and HandleSiegeMuster left them standing where they were recruited (RVR_RALLY_DELAY best=none, muster 40/80). Pure.
    /// </summary>
    public static int Capacity(bool bossTarget, bool defenseReaction, bool retake, int retakeCap, bool relicKeep) =>
        bossTarget ? RelicAssaultCap : defenseReaction ? 240 : retake ? retakeCap :
        SiegeScheduling ? RealmEventPolicy.AttackerCap(relicKeep) : relicKeep ? RelicAssaultCap : OrdinaryAssaultCap;

    // Battle start: the dynamic sieges use 85% of their attacker cap at the posts (half on a strike or at the
    // deadline); the legacy tests keep the 108/170 and 32/48 rules.
    private static bool Ready(ActiveEvent active, bool deadline, long nowTick) => SiegeScheduling
        ? Attendance(active, active.AttackerRealm, nowTick) >= RealmEventPolicy.DynamicStartThreshold(active.RelicKeep, deadline)
        : RealmEventPolicy.SiegeReady(active.RelicKeep, deadline, Attendance(active, active.AttackerRealm, nowTick),
            Attendance(active, active.DefenderRealm, nowTick));

    private static Plan CommittedPlan(Force force, IReadOnlyCollection<LiveObjective> objectives)
    {
        foreach (ActiveEvent active in Events.Values)
        {
            // A local route/candidate refresh is not an event cancellation.
            // Keep the committed destination while the normal route recovery
            // handles any temporary inability to reach it.
            LiveObjective target = objectives.FirstOrDefault(objective => objective.Id == active.TargetId) ?? active.Target;
            if (active.Attackers.ContainsKey(force.GroupId))
            {
                TryJoin(active.Attackers, force, Capacity(active));
                return ToPlan(active.RelicKeep ? Intent.AssaultRelicKeep : Intent.AssaultKeep, target, true,
                    "This force remains committed to the siege through defeat and regrouping.");
            }
            if (active.Defenders.ContainsKey(force.GroupId))
            {
                LiveObjective defensePatrol = DefensePatrolTarget(active, force.Realm);
                if (defensePatrol == null) continue;
                TryJoin(active.Defenders, force, DefenderCapFor(active));
                return ToPlan(Intent.DefendEvent, defensePatrol, true,
                    "This force remains committed to the defense patrol through defeat and regrouping.");
            }
            if (active.ThirdRealm.ContainsKey(force.GroupId))
            {
                LiveObjective thirdPatrol = DefensePatrolTarget(active, force.Realm);
                if (thirdPatrol == null) continue;
                TryJoin(active.ThirdRealm, force, SiegeRealmCap(active, OtherRealm(active)));
                return ToPlan(Intent.DefendEvent, thirdPatrol, true,
                    "This third-realm patrol remains committed to the besieged keep through defeat and regrouping.");
            }
        }

        foreach (var entry in CarrierEvents)
        foreach (var realm in entry.Value.Participants)
        {
            if (!realm.Value.ContainsKey(force.GroupId))
                continue;
            LiveObjective target = objectives.FirstOrDefault(objective => objective.Id == entry.Key) ?? CarrierTargets.GetValueOrDefault(entry.Key);
            if (target == null)
                continue;
            TryJoin(realm.Value, force, RelicChaseCap);
            return ToPlan(Intent.HuntEnemy, target, true, "This force remains committed to hunting the relic thief through defeat and regrouping.");
        }
        return null;
    }

    public sealed record BattleNotice(string TargetId, string Kind, eRealm Attacker, eRealm Defender,
        int Attackers, int Defenders, int ThirdRealm, int CapPerRealm, long RemainingMilliseconds,
        bool BattleStarted = false, int PresentAttackers = 0,
        bool Marching = false, int MusteredAttackers = 0, int MarchedAttackers = 0);

    /// <summary>Whether the dashboard's snapshot lists an event: before its clock runs out, or always while it is a raid's. Pure.</summary>
    public static bool SnapshotKeeps(long expiresTick, bool raid, long nowTick) => raid || expiresTick > nowTick;

    public static BattleNotice[] Snapshot()
    {
        lock (Sync)
        {
            Expire(GameLoop.GameLoopTime);
            // Owner 2026-12-08: a raid's event never expires on a leg (Expire skips it), so the dashboard keeps it past its clock.
            return Events.Values.Where(entry => SnapshotKeeps(entry.ExpiresTick, entry.RaidId != null, GameLoop.GameLoopTime))
                .Select(entry => new BattleNotice(entry.TargetId, entry.DefenseReaction ? "SIEGE — immediate defense response" : entry.BattleStarted ? "SIEGE — ongoing" : entry.RelicKeep ? "Relic siege rally" : "Keep siege rally",
                    entry.AttackerRealm, entry.DefenderRealm, entry.Attackers.Values.Sum(), entry.Defenders.Values.Sum(),
                    entry.ThirdRealm.Values.Sum(), Capacity(entry),
                    Math.Max(0, entry.ExpiresTick - GameLoop.GameLoopTime), entry.BattleStarted,
                    PresentAttackers: Attendance(entry, entry.AttackerRealm, GameLoop.GameLoopTime),
                    Marching: entry.Marching,
                    MusteredAttackers: MusterAttendance(entry, GameLoop.GameLoopTime),
                    MarchedAttackers: entry.MarchedAttackers)).ToArray();
        }
    }

    public sealed record RallyOrder(string TargetId, eRealm Attacker, eRealm Defender, int[] Slots, long RemainingMilliseconds,
        bool HomeMuster = false, RaidLeg Leg = null, string RaidId = null, int MusterIndex = 0, ArmyMusterPoints.Site MusterSite = null);

    /// <summary>
    /// Owner 2026-12-08: a group's place on the muster spiral: the one it already has, else the smallest no other group still in
    /// the event holds. Consecutive places keep the spiral tight (the first slot of an eight-slot block put ten groups on half a ring).
    /// </summary>
    public static int MusterIndexFor(IDictionary<string, int> indexes, ICollection<string> forces, string forceId)
    {
        if (indexes.TryGetValue(forceId, out int own)) return own;
        var used = indexes.Where(pair => pair.Key != forceId && forces.Contains(pair.Key)).Select(pair => pair.Value).ToHashSet();
        int index = 0;
        while (used.Contains(index)) index++;
        indexes[forceId] = index;
        return index;
    }

    /// <summary>
    /// Owner 2026-12-08: "l'esercito deve stare con il caporaid fino a quando l'assedio non può cominciare". Before a raid's siege
    /// battle starts, a raider inside the keep's arrival radius stays in the column behind the march leader instead of taking a
    /// siege-camp post, whenever another march leader stands in its region. Ordinary sieges keep their posts. Pure.
    /// </summary>
    public static bool RaidArmyStaysWithLeader(bool raidSiege, bool otherLeaderInRegion) => raidSiege && otherLeaderInRegion;

    /// <summary>Owner 2026-12-08: a raid's siege operators set up rams and engines only once the battle has started; an ordinary
    /// marching army still deploys them on arrival. Pure.</summary>
    public static bool SiegeJobsBeforeBattle(string raidId) => raidId == null;

    /// <summary>Owner 2026-12-08: a raid's march leader counts and helps a fighting column anywhere in its region, not only within
    /// ArmyCombatHoldRadius. Pure.</summary>
    public static bool RaidLeaderWatchesWholeColumn(bool raidMarch, bool isMarchLeader) => raidMarch && isMarchLeader;

    /// <summary>Owner 2026-12-08: a raid's march leader waits on the road while fewer than 60% of the column (eight or more) is
    /// around it; near includes the leader. Ordinary marches never wait on the road. Pure.</summary>
    public static bool RaidColumnHolds(bool raidMarch, int near, int marching) =>
        raidMarch && marching >= 8 && near * 10 < marching * 6;

    /// <summary>Owner 2026-12-08 (relic raid on Dun Lamfhota: 9 of 11 group leaders found their place beside the leader out of reach
    /// and walked the keep route alone, one to 3,368 units from the keep while the leader stood 93,000 away): a raid's group leader
    /// whose place is out of reach walks to the march leader itself. Only from another zone, while it is still farther from the
    /// target than the leader, does it keep the keep route; it never passes the leader. Pure.</summary>
    public static bool RaidUnreachableSlotGoesToLeader(bool raidMarch, bool sameZone, float botToTarget, float leaderToTarget) =>
        raidMarch && (sameZone || botToTarget <= leaderToTarget);

    // Quicker rallies (owner 2026-10-07: relic rallies took over an hour): 12 minutes to gather; a keep muster then has up to three extensions (12, 6 and 6 minutes, owner 2026-11-10).
    public const long HomeMusterMilliseconds = 12 * 60_000;
    /// <summary>
    /// Owner 2026-11-10: a keep muster is 12 minutes and then up to three extensions while it is still thin, 12, 6 and 6 minutes (36 in all;
    /// it was 12 and one extension of 5). The log of 2026-11-10 20:08-20:25: a muster of Midgard groups that had to cross to another
    /// frontier had 3 of 20 at the first deadline and 5 at the second, and failed.
    /// </summary>
    public static readonly long[] MusterExtensionsMilliseconds = [12 * 60_000, 6 * 60_000, 6 * 60_000];
    /// <summary>The first extension of a keep muster.</summary>
    public static long MusterExtensionMilliseconds => MusterExtensionsMilliseconds[0];
    // Relic sieges need the larger army (MarchThreshold 170). Run 9 (2026-10-14): the Dun Dagda muster marched at its
    // 12+5 minute deadline with 60 of 171 assigned, reached the keep with 12 and lost 186 bots to Hibernia. A relic
    // muster gets 25 minutes and, while it is under 120, up to six 10-minute extensions. Run 15 (2026-10-16): after two
    // extensions the Dun Dagda army marched with 98, about 60 reached the keep and the relic guards (three times a
    // keep guard's health, untouchable from range) and 44 defenders killed them in four minutes; run 13's 135 took the
    // gate to 3%.
    public const long RelicMusterMilliseconds = 25 * 60_000;
    public const long RelicMusterExtensionMilliseconds = 10 * 60_000;
    public const int RelicMusterExtensions = 6;
    // The army marches once it can start the battle on arrival (108 for a keep, 170 for a relic keep,
    // or 85% of the attackers assigned when fewer). Run 14: marching at 64 sent half an army against
    // full-strength defenders; it lost the field before the battle could start (34 present, then 8).
    public static int MarchThreshold(bool relic, int assigned) =>
        Math.Max(MinimumArmy, Math.Min(relic ? 170 : 108, assigned * 85 / 100));

    /// <summary>
    /// Owner 2026-11-01: an army never marches with fewer than this many (sixteen, two full groups; owner 2026-11-03: twenty,
    /// three groups of eight in practice). The night run sent armies of 8, 5 and
    /// even 2 against keeps with guards and a lord. A rally that has not gathered this many by its deadline fails; its forces go
    /// back to patrol. A siege forced by a player and a retake are not held to it.
    /// </summary>
    public const int MinimumArmy = AutonomousRvrCoalition.MinimumBots;

    /// <summary>
    /// Owner 2026-11-03: an assault still mustering whose assigned attackers are fewer than <see cref="MinimumArmy"/> may take a
    /// force away from its patrol; once it has them, a patrolling force is left alone.
    /// </summary>
    private static bool NeedsMinimumArmy(ActiveEvent active) =>
        !active.Marching && !active.BattleStarted && !active.DefenseReaction &&
        !AutonomousRvrCoalition.IsViable(RealGroups(active), active.Attackers.Values.Sum());

    /// <summary>The attacking groups that count as groups (four members or more); lone recruits are bots, not groups.</summary>
    private static int RealGroups(ActiveEvent active) =>
        active.Attackers.Values.Count(members => members >= AutonomousRvrCoalition.MinimumGroupMembers);

    /// <summary>Siege rework phase 2: the muster is a coalition when at least two groups and sixteen bots are at the muster point.</summary>
    private static bool MusterViable(ActiveEvent active) =>
        AutonomousRvrCoalition.IsViable(active.Mustered.Values.Select(entry => entry.Force).Distinct(StringComparer.Ordinal)
            .Count(force => active.Attackers.TryGetValue(force, out int members) && members >= AutonomousRvrCoalition.MinimumGroupMembers),
            active.Mustered.Count);

    /// <summary>Attackers at their posts that open a marched siege without the leader: 60% of the army that marched, at least 8.</summary>
    public static int ArrivalQuorum(int marchedAttackers) => Math.Max(8, marchedAttackers * 6 / 10);

    /// <summary>The march leader reached the keep: the marched army attacks at once.</summary>
    public static void ReportArmyArrived(string targetId, long nowTick)
    {
        lock (Sync)
            if (Events.TryGetValue(targetId, out var active) && !active.BattleStarted && MarchedArmy(active))
                StartBattle(active, nowTick, "the marching army reached the keep and attacks at once; defenders and third-realm reinforcements may respond");
    }

    /// <summary>An army that mustered at home and has been given the march order (the start threshold already met).</summary>
    private static bool MarchedArmy(ActiveEvent active) =>
        active.Marching && active.MusterDeadlineTick != 0 && !active.DefenseReaction;

    /// <summary>
    /// The realm that lost a keep to a player's attack makes one organised attempt to take it back: a short muster at
    /// its outpost, a march, then the strike on arrival, sized like the defense that failed. It ends when the keep is
    /// retaken or after 30 minutes of battle; it never repeats (a retake is not a player defense).
    /// </summary>
    private static void StartRetake(ActiveEvent lost, eRealm newOwner, long nowTick)
    {
        eRealm retaker = lost.DefenderRealm;
        if (retaker is not (eRealm.Albion or eRealm.Midgard or eRealm.Hibernia) || retaker == newOwner) return;
        Cooldowns.Remove(lost.TargetId);
        var target = lost.Target with { OwningRealm = newOwner };
        var retake = new ActiveEvent
        {
            TargetId = target.Id, Target = target, AttackerRealm = retaker, DefenderRealm = newOwner,
            RelicKeep = lost.RelicKeep, CreatedTick = nowTick, Retake = true,
            RetakeCap = Math.Max(64, ResponseCap(true, lost.DefenseScale)),
            ExpiresTick = nowTick + RetakeMusterMilliseconds + RealmEventPolicy.RecruitmentMilliseconds,
        };
        Events[target.Id] = retake;
        LogKeepDefenderCap(retake, "retake");
        BeginMuster(retake, nowTick, RetakeMusterMilliseconds);
        string loser = GlobalConstants.RealmToName(retaker);
        RealmEventNotices.Queue(target.Id, retaker, $"{Place(target.Name)} has fallen! Rally at the outpost: we take it back.");
        RealmEventNotices.QueueScreen(target.Id, retaker, $"{loser} rallies to retake {Place(target.Name)}!", AnnouncementKind.RvrBattleground);
        RealmEventNotices.QueueScreen(target.Id, newOwner, $"{loser} is rallying to take back {Place(target.Name)}!", AnnouncementKind.RvrBattleground);
        RealmEventRecords.Begin(target.Id, target.Name, target.IsRelicKeep ? "Relic keep" : "Keep", loser,
            "Retake attempt after a player captured the keep; one try");
        var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
        if (log.IsInfoEnabled) log.Info($"RVR_RETAKE_STARTED target={target.Id} keep=\"{target.Name}\" retaker={loser} " +
            $"holder={GlobalConstants.RealmToName(newOwner)} cap={retake.RetakeCap} musterMinutes={RetakeMusterMilliseconds / 60_000}");
    }

    /// <summary>Owner 2026-12-06: record the defender cap rolled for this bot keep siege.</summary>
    private static void LogKeepDefenderCap(ActiveEvent active, string source)
    {
        if (active == null || active.RelicKeep || active.DefenseReaction)
            return;
        var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
        if (log.IsInfoEnabled)
            log.Info($"RVR_KEEP_DEFENDER_CAP target={active.TargetId} keep=\"{active.Target?.Name}\" " +
                     $"defenders={active.KeepDefenderCap} source={source}");
    }

    private static void BeginMuster(ActiveEvent active, long nowTick, long milliseconds = HomeMusterMilliseconds)
    {
        if (active.RelicKeep && !active.Retake && milliseconds == HomeMusterMilliseconds) milliseconds = RelicMusterMilliseconds;
        active.Marching = false;
        active.MusterDeadlineTick = nowTick + milliseconds;
        // The forward rally keeps its full hour after the march order.
        active.ExpiresTick = Math.Max(active.ExpiresTick, nowTick + Math.Max(milliseconds, HomeMusterMilliseconds) + RealmEventPolicy.RecruitmentMilliseconds);
    }

    /// <summary>The losing realm musters (80% of its army; owner 2026-11-10: 5 minutes plus up to five extensions of 5) for its one retake attempt, then fights for 30.</summary>
    public const long RetakeMusterMilliseconds = 5 * 60_000;
    /// <summary>Owner 2026-11-10: the muster of a retake is 5 minutes and, while it is still thin, up to five extensions of 5 minutes (30 in all).</summary>
    public const long RetakeMusterExtensionMilliseconds = 5 * 60_000;
    public const int RetakeMusterExtensions = 5;
    public const long RetakeBattleMilliseconds = 30 * 60_000;

    /// <summary>How many gathered attackers a retake waits for before it marches: 80% of the force, capped at six.</summary>
    public static int RetakeWaveSize(int called) => Math.Max(Math.Min(called, 6), called * 80 / 100);

    private static int MusterAttendance(ActiveEvent active, long nowTick) => active.Mustered.Values
        .Count(entry => nowTick - entry.Tick <= AttendanceFreshnessMilliseconds && entry.Bot?.IsAlive == true &&
            entry.Bot.ObjectState == GameObject.eObjectState.Active && active.Attackers.ContainsKey(entry.Force));

    /// <summary>Owner 2026-12-05: every assigned attacking group has its leader at the border/portal
    /// keep muster. The march order waits for all of them, so no assigned group is left behind.</summary>
    private static bool AllAssignedGroupsMustered(ActiveEvent active, long nowTick)
    {
        if (active.Attackers.Count == 0)
            return false;
        return AllGroupsAtMuster(active.Attackers.Keys.ToArray(), MusteredGroupLeaders(active, nowTick).ToArray());
    }

    /// <summary>The assigned attacking groups whose living leader stands at the muster now.</summary>
    private static HashSet<string> MusteredGroupLeaders(ActiveEvent active, long nowTick)
    {
        var leaders = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in active.Mustered.Values)
        {
            if (nowTick - entry.Tick > AttendanceFreshnessMilliseconds)
                continue;
            if (entry.Bot?.IsAlive != true || entry.Bot.ObjectState != GameObject.eObjectState.Active)
                continue;
            if (!active.Attackers.ContainsKey(entry.Force))
                continue;
            if (entry.Bot.Group != null && entry.Bot.Group.LivingLeader != entry.Bot)
                continue;
            leaders.Add(entry.Force);
        }
        return leaders;
    }

    public enum RaidMusterOutcome
    {
        March,
        MarchWithPresent,
        Extend,
        Fail,
    }

    /// <summary>
    /// Owner 2026-12-07 (Q1, T1): the raid's opening muster at its deadline. Every group there: march. Otherwise, at most
    /// <paramref name="missingGroupsTolerance"/> groups missing with at least one present: march with those present. A larger
    /// shortfall takes the next extension, but only when a group arrived since the last deadline and an extension is left;
    /// else the raid fails. <paramref name="missingGroupsTolerance"/> 0 keeps the old all-groups rule. Pure.
    /// </summary>
    public static RaidMusterOutcome DecideRaidMuster(bool allPresent, int groupsAssigned, int groupsPresent,
        int groupsAtLastDeadline, int missingGroupsTolerance, int extensionsUsed, IReadOnlyList<int> extensions, out int minutes)
    {
        minutes = 0;
        if (allPresent)
            return RaidMusterOutcome.March;
        int missing = Math.Max(0, groupsAssigned - groupsPresent);
        int tolerance = Math.Max(0, missingGroupsTolerance);
        if (tolerance > 0 && groupsPresent > 0 && missing <= tolerance)
            return RaidMusterOutcome.MarchWithPresent;
        if (extensions == null || extensionsUsed >= extensions.Count || groupsPresent <= groupsAtLastDeadline)
            return RaidMusterOutcome.Fail;
        minutes = extensions[extensionsUsed];
        return RaidMusterOutcome.Extend;
    }

    /// <summary>Owner 2026-12-05: pure group-level check used by the border-keep march order.</summary>
    public static bool AllGroupsAtMuster(IReadOnlyCollection<string> assigned, IReadOnlyCollection<string> present) =>
        assigned != null && assigned.Count > 0 && present != null && assigned.All(group => present.Contains(group));

    /// <summary>The organizing group's leader stands at the muster (owner 2026-11-03); the deadline marches without it.</summary>
    private static bool OrganizerHasArrived(ActiveEvent active)
    {
        SyncCoalition(active);
        return AutonomousRvrCoalition.OrganizerArrived(active.Coalition.Leader,
            active.Mustered.Values.Select(entry => (entry.Force, entry.Bot?.Group?.LivingLeader == entry.Bot)));
    }

    /// <summary>
    /// Owner 2026-12-11 (dragon raid review): a raid on a boss never starts a siege battle, so the siege clock would end it 60
    /// minutes after the march order (Cleanup ends every event past its clock), also while it waits for the landing or fights. Its
    /// end belongs to the raid (the boss slain, the march too slow, the army fallen, STOP); the clock is only a safety net of
    /// <see cref="BossRaidLifetimeMilliseconds"/>, finite because the rally order turns the time left into a TimeSpan.
    /// </summary>
    public const long BossRaidLifetimeMilliseconds = 24 * 60 * 60_000L;

    /// <summary>How long an event lives after its march order: a boss raid's safety net, a relic keep's long march, else one hour. Pure.</summary>
    public static long MarchExpiryMilliseconds(bool relicKeep, bool bossTarget) =>
        bossTarget ? BossRaidLifetimeMilliseconds : relicKeep ? RelicMarchMilliseconds : RealmEventPolicy.RecruitmentMilliseconds;

    private static void GiveMarchOrder(ActiveEvent active, long nowTick, string reason)
    {
        if (active.Marching) return;
        active.Marching = true;
        if (active.RaidId != null && active.RaidMarchTick == 0)
            active.RaidMarchTick = nowTick;
        // Owner 2026-12-05: the groups that depart are the assigned groups present at the border keep;
        // no new group joins this march after the order. Relic and player-forced sieges keep their old flow.
        active.RosterClosed = active.RaidId != null || !active.RelicKeep && !active.Forced && !active.Retake;
        active.MarchedAttackers = MusterAttendance(active, nowTick);
        // A relic keep lies deep in the enemy realm: the Dun Dagda army (run 4) needed well over an hour from its
        // Emain Macha muster through the defenders on the way and failed at the one-hour mark.
        active.ExpiresTick = Math.Max(active.ExpiresTick, nowTick + MarchExpiryMilliseconds(active.RelicKeep, active.BossTarget));
        RealmEventNotices.Queue(active.TargetId, active.AttackerRealm, active.BossTarget
            ? $"The army marches on {active.Target.Name}!"
            : $"The army marches on {Place(active.Target.Name)}! Form up at the siege camp.");
        var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
        if (log.IsInfoEnabled) log.Info($"RVR_SIEGE_MARCH target={active.TargetId} mustered={MusterAttendance(active, nowTick)} reason=\"{reason}\"");
        // Owner 2026-12-11 (dragon raid, C3): a boss has no keep to march on; the raid's first leg starts with the march order,
        // so the army never stands without an order between the muster and the raid's next pulse.
        if (active.MarchLeg is { } leg)
        {
            active.MarchLeg = null;
            InstallRaidLeg(active, leg.Kind, leg.Name, leg.Region, leg.X, leg.Y, leg.Z, leg.Follow, leg.AtKeep, leg.HoldMilliseconds,
                leg.NoKeepApproach, leg.ArrivalRadius);
        }
    }

    /// <summary>
    /// The live leader of a marching army (the mustered attacker with the lowest id; the next one takes over if it
    /// falls). Null before the march, once the battle has started, or for an event without a muster.
    /// </summary>
    /// <summary>
    /// A siege objective's name as players read it in announcements. Objectives are labelled "keep Caer Sursbrooke" /
    /// "relic keep Dun Dagda" (bot goal lists), and the announcements added "the keep" again: "Our army has laid siege to
    /// the keep keep Caer Sursbrooke!" (owner report 2026-10-16).
    /// </summary>
    public static string Place(string objectiveName)
    {
        if (string.IsNullOrEmpty(objectiveName)) return objectiveName;
        foreach (string prefix in new[] { "relic keep ", "keep " })
            if (objectiveName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return objectiveName.Substring(prefix.Length);
        return objectiveName;
    }

    /// <summary>
    /// Owner 2026-11-25: the fallen march leader's group keeps the march through the successor the coordinator promotes.
    /// The election can run before that promotion; this check hands the march to the successor as soon as it appears, and
    /// forgets the claim when the group has no live army member left.
    /// </summary>
    private static void PromotePendingMarchSuccessor(ActiveEvent active, long nowTick)
    {
        if (string.IsNullOrEmpty(active.SuccessorForce))
            return;
        GameBot successor = null;
        bool forceAlive = false;
        foreach (var (force, _, bot, _) in active.Mustered.Values)
        {
            if (!string.Equals(force, active.SuccessorForce, StringComparison.Ordinal) || !IsLiveArmyMember(active, bot) ||
                active.StaleLeaders.ContainsKey(bot.DatabaseID))
                continue;
            forceAlive = true;
            if (bot.Group?.LivingLeader == bot)
            {
                successor = bot;
                break;
            }
        }
        if (successor != null)
        {
            if (active.MarchLeader != successor)
            {
                GameBot previous = active.MarchLeader;
                var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
                if (log.IsInfoEnabled) log.Info($"RVR_MARCH_LEADER_SUCCEEDED target={active.TargetId} " +
                    $"from=\"{previous?.Name}\" to=\"{successor.Name}\" successorForce={active.SuccessorForce} pending=true");
                active.MarchLeader = successor;
                SyncMarchLeaderFlag(active, previous);
                active.MarchLeaderSinceTick = nowTick;
            }
            active.SuccessorForce = null;
            return;
        }
        if (!forceAlive)
            active.SuccessorForce = null;
    }

    public static GameBot MarchLeader(string targetId)
    {
        lock (Sync)
        {
            if (!Events.TryGetValue(targetId, out var active))
                return null;
            if (active.Mustered.Count == 0 ||
                !(active.RaidLeg?.Kind == RaidLegKind.March || !active.BattleStarted && active.Marching))
            {
                // No column to lead any more: a flag left from the march would keep the speed penalty on the old leader.
                ClearMarchLeader(active);
                return null;
            }
            long now = GameLoop.GameLoopTime;
            // Owner 2026-12-07 (C4e): the leader the raid set (the relic carrier) leads while it lives, whatever its silence;
            // once it falls the ordinary succession takes over from its group.
            if (active.RaidArmyLeader != null)
            {
                if (RaidLeaderStands(active.RaidArmyLeader.IsAlive, active.RaidArmyLeader.ObjectState == GameObject.eObjectState.Active))
                {
                    GameBot previousArmyLeader = active.MarchLeader;
                    active.MarchLeader = active.RaidArmyLeader;
                    SyncMarchLeaderFlag(active, previousArmyLeader);
                    active.MarchLeaderHeartbeatTick = now;
                    return active.MarchLeader;
                }
                var lostLog = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
                if (lostLog.IsInfoEnabled) lostLog.Info($"RAID_ARMY_LEADER_LOST raid={active.RaidId} leader=\"{active.RaidArmyLeader.Name}\"");
                ClearMarchLeader(active);
                active.RaidArmyLeader = null;
                SyncMarchLeaderFlag(active);
            }
            PromotePendingMarchSuccessor(active, now);
            if (IsLiveArmyMember(active, active.MarchLeader))
            {
                // Run 2026-10-13: the relic army for Castle Excalibur waited 45 minutes at Hadrian's Wall
                // ("Waiting with the army") behind a leader whose group sat at its rendezvous and never led.
                // A leader in a fight is leading too: the column holds or joins it (run 6: armies fought all the way
                // and their leaders were replaced every minute).
                // Owner 2026-11-03: the organizer's leader gets two minutes before it is replaced - it often reaches the
                // muster, but is still crossing or forming up when the army is told to march (seen twice on 2026-11-03).
                long silence = MarchLeaderSilenceLimit(IsOrganizerLeader(active, active.MarchLeader));
                if (now - Math.Max(active.MarchLeaderSinceTick, active.MarchLeaderHeartbeatTick) < silence ||
                    active.MarchLeader.InCombatInLast((int)silence))
                    return active.MarchLeader;
                active.StaleLeaders[active.MarchLeader.DatabaseID] = now + MarchLeaderStaleMilliseconds;
                var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
                if (log.IsInfoEnabled) log.Info($"RVR_MARCH_LEADER_REPLACED target={targetId} leader={active.MarchLeader.Name} " +
                    $"reason=\"no leading turn for {silence / 1000} seconds\"");
            }
            foreach (long id in active.StaleLeaders.Where(pair => pair.Value <= now).Select(pair => pair.Key).ToArray())
                active.StaleLeaders.Remove(id);
            // Run 5: most of the Castle Excalibur army sat at its parties' rendezvous, and picking leaders by id
            // replaced one every 30 seconds for an hour. Prefer a marcher that is actually taking march turns.
            GameBot[] candidates = active.Mustered.Values.Select(entry => entry.Bot)
                .Where(bot => IsLiveArmyMember(active, bot) && !active.StaleLeaders.ContainsKey(bot.DatabaseID)).ToArray();
            // Owner 2026-11-25: the fallen march leader's own group keeps the march through the successor the coordinator
            // promoted. The coalition order decides only when that group has no living leader; with no living group leader
            // at all the army has no head, and a plain member is never elected (the event ends as a failed rally or a
            // defended siege).
            string successorForce = active.SuccessorForce;
            if (string.IsNullOrEmpty(successorForce) && active.MarchLeader is { IsAlive: false })
            {
                successorForce = active.MarchLeader.TempProperties.GetProperty<string>("RvrEventForce");
                if (active.Mustered.TryGetValue(active.MarchLeader.DatabaseID, out var lostEntry))
                    successorForce = lostEntry.Force;
                if (!string.IsNullOrEmpty(successorForce))
                    active.SuccessorForce = successorForce;
            }
            long? coalitionLeader = AutonomousRvrCoalition.PickMarchLeader(active.Coalition.Groups,
                active.Mustered.Values.Where(entry => candidates.Contains(entry.Bot))
                    .Select(entry => (entry.Force, entry.Bot.DatabaseID, entry.Bot.Group?.LivingLeader == entry.Bot)),
                successorForce);
            GameBot previous = active.MarchLeader;
            active.MarchLeader = coalitionLeader is long leaderId
                ? candidates.First(bot => bot.DatabaseID == leaderId)
                : null;
            SyncMarchLeaderFlag(active, previous);
            // The fallback leader from another group is temporary: SuccessorForce stays set until the lost group's successor
            // appears or the group has no live member left.
            if (active.MarchLeader != null && !string.IsNullOrEmpty(successorForce) &&
                active.Mustered.TryGetValue(active.MarchLeader.DatabaseID, out var electedEntry) &&
                string.Equals(electedEntry.Force, successorForce, StringComparison.Ordinal))
                active.SuccessorForce = null;
            active.MarchLeaderSinceTick = now;
            if (active.MarchLeader != previous)
            {
                var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
                if (log.IsInfoEnabled) log.Info($"RVR_MARCH_LEADER_SUCCEEDED target={targetId} from=\"{previous?.Name}\" " +
                    $"to=\"{active.MarchLeader?.Name}\" successorForce={successorForce ?? "none"} " +
                    $"groupLeader={active.MarchLeader != null && active.MarchLeader.Group?.LivingLeader == active.MarchLeader}");
            }
            return active.MarchLeader;
        }
    }

    public const long MarchLeaderSilenceMilliseconds = 30_000;
    /// <summary>How long the organizing group's leader may go without a leading turn before the army replaces it.</summary>
    public const long OrganizerSilenceMilliseconds = 120_000;

    public static long MarchLeaderSilenceLimit(bool organizerLeader) =>
        organizerLeader ? OrganizerSilenceMilliseconds : MarchLeaderSilenceMilliseconds;

    private static bool IsOrganizerLeader(ActiveEvent active, GameBot bot) =>
        bot != null && active.Coalition.Leader is string organizer && bot.Group?.LivingLeader == bot &&
        active.Mustered.TryGetValue(bot.DatabaseID, out var entry) && string.Equals(entry.Force, organizer, StringComparison.Ordinal);
    public const long MarchLeaderStaleMilliseconds = 10 * 60_000;

    /// <summary>A marcher took a march turn; for the leader that is a leading turn (walking, regrouping or holding).</summary>
    public static void ReportMarchLeading(string targetId, GameBot bot)
    {
        lock (Sync)
            if (Events.TryGetValue(targetId, out var active) && bot != null)
            {
                active.MarchTurns[bot.DatabaseID] = GameLoop.GameLoopTime;
                if (active.MarchLeader == bot) active.MarchLeaderHeartbeatTick = GameLoop.GameLoopTime;
            }
    }

    /// <summary>True when this marcher took a march turn within the silence limit (it is walking, holding or fighting with the army).</summary>
    public static bool IsMarching(string targetId, GameBot bot)
    {
        lock (Sync)
            return bot != null && Events.TryGetValue(targetId, out var active) &&
                   active.MarchTurns.TryGetValue(bot.DatabaseID, out long turn) &&
                   GameLoop.GameLoopTime - turn < MarchLeaderSilenceMilliseconds;
    }

    /// <summary>
    /// Owner 2026-12-12: a raid is on a march leg. Pure: an ordinary siege has no raid id, a muster or an arrived leg is not a
    /// march, and the engage leg is a fight. Tested.
    /// </summary>
    public static bool IsRaidMarch(string raidId, RaidLegKind? kind, long arrivedTick) =>
        !string.IsNullOrEmpty(raidId) && kind == RaidLegKind.March && arrivedTick == 0;

    /// <summary>Owner 2026-12-13: fast flag kept in step with the raid march leader, so a pulsing speed song does not scan events.</summary>
    public const string MarchLeaderFlagKey = "RvrMarchLeader";

    /// <summary>
    /// Owner 2026-12-12: true while this bot is the march leader of an active raid march. The flag mirrors the event scan it
    /// replaced: the bot is the event's march leader or army leader, the event still has a mustered army, the bot is a live army
    /// member, and the raid is on a march leg that has not arrived yet.
    /// </summary>
    public static bool IsMarchLeader(GameLiving living) =>
        living is GameBot bot && bot.TempProperties.GetProperty<bool>(MarchLeaderFlagKey);

    /// <summary>
    /// Owner 2026-12-13: puts <see cref="MarchLeaderFlagKey"/> exactly on the event's current raid march leader, or leaves it off.
    /// Called on leader changes and force removals only, never on a speed pulse. <paramref name="previous"/> is the leader the
    /// caller replaced, so its flag is cleared even if the event fields already point elsewhere.
    /// </summary>
    private static void SyncMarchLeaderFlag(ActiveEvent active, GameBot previous = null)
    {
        if (active == null)
            return;
        previous?.TempProperties.RemoveProperty(MarchLeaderFlagKey);
        active.MarchLeader?.TempProperties.RemoveProperty(MarchLeaderFlagKey);
        if (active.RaidArmyLeader != null && active.RaidArmyLeader != active.MarchLeader)
            active.RaidArmyLeader.TempProperties.RemoveProperty(MarchLeaderFlagKey);

        // The same rules the old per-pulse event scan used: no mustered army or no live raid march means nobody leads.
        if (active.Mustered.Count == 0 || !IsRaidMarch(active.RaidId, active.RaidLeg?.Kind, active.RaidLegArrivedTick))
            return;
        if (active.MarchLeader != null && IsLiveArmyMember(active, active.MarchLeader))
            active.MarchLeader.TempProperties.SetProperty(MarchLeaderFlagKey, true);
        if (active.RaidArmyLeader != null && active.RaidArmyLeader != active.MarchLeader &&
            IsLiveArmyMember(active, active.RaidArmyLeader))
            active.RaidArmyLeader.TempProperties.SetProperty(MarchLeaderFlagKey, true);
    }

    /// <summary>Clears the flag of every leader the event may still carry (event end, leg start/arrival/clear).</summary>
    private static void ClearMarchLeader(ActiveEvent active)
    {
        if (active == null)
            return;
        active.MarchLeader?.TempProperties.RemoveProperty(MarchLeaderFlagKey);
        if (active.RaidArmyLeader != null && active.RaidArmyLeader != active.MarchLeader)
            active.RaidArmyLeader.TempProperties.RemoveProperty(MarchLeaderFlagKey);
    }

    /// <summary>The mustered attackers still alive and in the world (the marching column).</summary>
    public static GameBot[] ArmyMembers(string targetId)
    {
        lock (Sync)
            return Events.TryGetValue(targetId, out var active) && (!active.BattleStarted || active.RaidLeg?.Kind == RaidLegKind.March)
                ? active.Mustered.Values.Select(entry => entry.Bot).Where(bot => IsLiveArmyMember(active, bot)).Distinct().ToArray()
                : [];
    }

    /// <summary>True while the bot is in the marching column of that army (the same rule as <see cref="ArmyMembers"/>).</summary>
    public static bool IsInArmyColumn(string targetId, GameBot bot)
    {
        if (bot == null || string.IsNullOrEmpty(targetId))
            return false;
        lock (Sync)
            return Events.TryGetValue(targetId, out var active) && (!active.BattleStarted || active.RaidLeg?.Kind == RaidLegKind.March) &&
                   active.Mustered.Values.Any(entry => entry.Bot == bot) && IsLiveArmyMember(active, bot);
    }

    private static bool IsLiveArmyMember(ActiveEvent active, GameBot bot) =>
        bot != null && CountsInTheColumn(bot.IsAlive, bot.ObjectState == GameObject.eObjectState.Active,
            active.Attackers.ContainsKey(bot.TempProperties.GetProperty<string>("RvrEventForce") ?? $"rvr-{bot.DatabaseID}"),
            bot.WaitingAtFrontierKeep);

    /// <summary>
    /// Owner 2026-11-14: a casualty that released stays at its keep until its leader fetches it, so it is not part of the marching
    /// column. It used to count: the release point is the muster in the target's frontier, so it stood in the keep's region, held the
    /// leader's regroup stops and the twelve-minute wait at the camp edge, and could be chosen to lead the army from the keep. Pure.
    /// </summary>
    public static bool CountsInTheColumn(bool alive, bool inWorld, bool attacker, bool waitingAtFrontierKeep) =>
        alive && inWorld && attacker && !waitingAtFrontierKeep;

    /// <summary>An attacker at (or leaving) its border-keep muster post.</summary>
    public static void ReportMusterAttendance(string targetId, string forceId, long botId, bool inPosition, long nowTick,
        GameBot bot, Vector3 position)
    {
        lock (Sync)
        {
            if (!Events.TryGetValue(targetId, out var active)) return;
            if (active.Marching || !active.Attackers.ContainsKey(forceId)) return;
            if (inPosition) active.Mustered[botId] = (forceId, nowTick, bot, position);
            else active.Mustered.Remove(botId);
            // Owner 2026-12-07: a raid marches as soon as the leader of every assigned group is at the muster.
            if (active.RaidId != null)
            {
                if (AllAssignedGroupsMustered(active, nowTick))
                    GiveMarchOrder(active, nowTick, "relic raid: every assigned group is at the muster");
                return;
            }
            int assigned = active.Attackers.Values.Sum();
            int gathered = MusterAttendance(active, nowTick);
            // Owner 2026-12-05: an automatic border-keep march starts only when every assigned group
            // is there. A forced, retake or relic siege keeps its old threshold.
            bool allGroups = !active.RelicKeep && !active.Forced && !active.Retake;
            bool ready = allGroups
                ? gathered >= MinimumArmy && AllAssignedGroupsMustered(active, nowTick)
                : gathered >= (active.Retake ? RetakeWaveSize(assigned) : MarchThreshold(active.RelicKeep, assigned));
            if (ready && OrganizerHasArrived(active))
                GiveMarchOrder(active, nowTick, allGroups
                    ? "all assigned groups mustered at the border keep"
                    : "enough attackers mustered at the border keep");
        }
    }

    private static eRealm OtherRealm(ActiveEvent active) =>
        new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia }.First(realm => realm != active.AttackerRealm && realm != active.DefenderRealm);

    /// <summary>
    /// The forces an ending event releases: every one for a siege; for a raid, its defenders, its third realm and its
    /// reinforcements still in it (the raid core releases its roster). Pure.
    /// </summary>
    public static IEnumerable<string> EndReleases(bool raid, IEnumerable<string> attackers, IEnumerable<string> defenders,
        IEnumerable<string> thirdRealm, IReadOnlySet<string> reinforcements) =>
        (raid ? attackers.Where(reinforcements.Contains) : attackers).Concat(defenders).Concat(thirdRealm).ToArray();

    private static Dictionary<string, int> Participants(ActiveEvent active, eRealm realm) =>
        realm == active.AttackerRealm ? active.Attackers : realm == active.DefenderRealm ? active.Defenders : active.ThirdRealm;

    /// <summary>
    /// Where a dead attacker of a running siege releases: its realm's muster for that frontier (the portal outpost the
    /// army gathered at, where its frontier teleporter lands), not the capital. Run 17 (2026-10-17): the Dun Dagda army
    /// fell from 121 at the keep to 39 in an hour; every dead Midgard attacker released in Jordheim and was still on
    /// the road when the battle was lost. Defenders and the third realm use the general frontier release (their border
    /// keep) instead of this attacker-only path.
    /// </summary>
    public static bool TrySiegeRelease(string forceId, eRealm realm, long nowTick, out ushort region, out Point3D point)
    {
        region = 0; point = null;
        LiveObjective target;
        lock (Sync)
        {
            Expire(nowTick);
            var active = Events.Values.FirstOrDefault(entry => realm == entry.AttackerRealm && entry.Attackers.ContainsKey(forceId));
            if (active == null) return false;
            target = active.Target;
        }
        if (!AutonomousRvrStaging.TryGetSiegeMuster(realm, target.RegionId, out AutonomousRvrStaging.BorderKeep muster))
            return false;
        region = muster.RegionId;
        point = new Point3D((int)muster.Position.X, (int)muster.Position.Y, (int)muster.Position.Z);
        return true;
    }

    public static RallyOrder GetRallyOrder(string forceId, eRealm realm, long nowTick)
    {
        lock (Sync)
        {
            Expire(nowTick);
            // Owner 2026-12-07: a raid's groups follow its current leg, also after the siege battle has started.
            var leg = Events.Values.FirstOrDefault(entry => entry.RaidLeg != null && entry.AttackerRealm == realm &&
                entry.Attackers.ContainsKey(forceId));
            if (leg != null)
            {
                RefreshEscortLeg(leg);
                return new(leg.TargetId, leg.AttackerRealm, leg.DefenderRealm, [], 0, false, leg.RaidLeg,
                    MusterIndex: MusterIndexFor(leg.MusterIndexes, leg.Attackers.Keys, forceId));
            }
            // Only an attacking army musters. Defenders and the third realm are patrols at the keep now (owner 2026-12-01).
            var active = Events.Values.FirstOrDefault(entry => !entry.BattleStarted && entry.AttackerRealm == realm &&
                entry.Attackers.ContainsKey(forceId));
            if (active == null) return null;
            var participants = active.Attackers;
            int count = participants[forceId];
            // Reuse freed posts even when differently sized warbands leave
            // gaps. Exact 128 attendance must not depend on divisibility by eight.
            if (!active.Slots.TryGetValue(forceId, out int[] slots) || slots.Length != count)
            {
                var used = participants.Keys.Where(id => id != forceId && active.Slots.ContainsKey(id))
                    .SelectMany(id => active.Slots[id]).ToHashSet();
                slots = count >= AutonomousRvrCoalition.MinimumGroupMembers
                    ? AutonomousRvrRally.BlockAlignedSlots(used, count, Capacity(active)) : null;
                slots ??= Enumerable.Range(0, Capacity(active)).Where(slot => !used.Contains(slot)).Take(count).ToArray();
                active.Slots[forceId] = slots;
            }
            return new(active.TargetId, active.AttackerRealm, active.DefenderRealm, slots, active.ExpiresTick - nowTick,
                !active.Marching, null, active.RaidId, MusterIndexFor(active.MusterIndexes, active.Attackers.Keys, forceId),
                active.MusterSite);
        }
    }

    public static bool IsRallying(string forceId, long nowTick)
    {
        lock (Sync)
            return Events.Values.Any(entry => !entry.BattleStarted && entry.ExpiresTick > nowTick &&
                (entry.Attackers.ContainsKey(forceId) || entry.Defenders.ContainsKey(forceId) || entry.ThirdRealm.ContainsKey(forceId)));
    }

    /// <summary>
    /// A force in any running siege, mustering and marching included. Run 8 (2026-10-14): the relic army for Dun Dagda
    /// spent ninety minutes "Marching with the army" while its groups' rendezvous held them ("Meeting up with group",
    /// "Waiting for regroup leader"), some still in Midgard; the rendezvous stood aside only once a battle had begun.
    /// </summary>
    /// <summary>
    /// Owner 2026-12-08: "può andare a prendere i gruppi in attesa ma solo prima che la marcia dell'esercito inizi". True once the
    /// event's army has had its march order or its battle has begun; an unknown target counts as marched, so nothing leaves it.
    /// </summary>
    public static bool ArmyHasMarched(string targetId)
    {
        lock (Sync)
            return targetId == null || !Events.TryGetValue(targetId, out var active) || ArmyHasMarched(active.Marching, active.BattleStarted);
    }

    /// <summary>Pure form of <see cref="ArmyHasMarched(string)"/>.</summary>
    public static bool ArmyHasMarched(bool marching, bool battleStarted) => marching || battleStarted;

    public static bool IsEventForce(string forceId, long nowTick)
    {
        lock (Sync)
            return Events.Values.Any(entry => entry.ExpiresTick > nowTick &&
                (entry.Attackers.ContainsKey(forceId) || entry.Defenders.ContainsKey(forceId) || entry.ThirdRealm.ContainsKey(forceId))) ||
                CarrierEvents.Values.Any(entry => entry.ExpiresTick > nowTick && entry.Participants.Values.Any(realm => realm.ContainsKey(forceId)));
    }

    public static bool IsBattleForce(string forceId, long nowTick)
    {
        lock (Sync)
            return Events.Values.Any(entry => entry.BattleStarted && entry.ExpiresTick > nowTick &&
                (entry.Attackers.ContainsKey(forceId) || entry.Defenders.ContainsKey(forceId) || entry.ThirdRealm.ContainsKey(forceId))) ||
                CarrierEvents.Values.Any(entry => entry.ExpiresTick > nowTick && entry.Participants.Values.Any(realm => realm.ContainsKey(forceId)));
    }

    /// <summary>Owner 2026-11-25: only the force on the attacker list of its event keeps its own assault march; defenders and
    /// the third realm follow their group leader like a patrol. The realm is part of the check, so a force id reused by another
    /// realm never counts.</summary>
    public static bool IsAttackingForce(string forceId, eRealm realm, long nowTick)
    {
        lock (Sync)
            return Events.Values.Any(entry => entry.ExpiresTick > nowTick && entry.AttackerRealm == realm &&
                entry.Attackers.ContainsKey(forceId));
    }

    public static Plan KeepPlan(string forceId, eRealm realm, long nowTick)
    {
        lock (Sync)
        {
            var active = Events.Values.FirstOrDefault(entry => entry.ExpiresTick > nowTick && Participants(entry, realm).ContainsKey(forceId));
            if (active == null) return null;
            if (active.Defenders.ContainsKey(forceId) || active.ThirdRealm.ContainsKey(forceId))
            {
                LiveObjective patrol = DefensePatrolTarget(active, realm);
                if (patrol == null) return null;
                return ToPlan(Intent.DefendEvent, patrol, true, "Return to the defense patrol at the keep");
            }
            return ToPlan(active.RelicKeep ? Intent.AssaultRelicKeep : Intent.AssaultKeep, active.Target, true,
                active.BattleStarted ? "Return to the ongoing siege" : "Assemble at the physical siege rally");
        }
    }

    /// <summary>
    /// Owner 2026-11-01: every force currently committed to a live event, with its realm. The faction-chat announcement
    /// (AutonomousRvrChatAnnouncer) reads the leader's next objective from this, then asks KeepPlan for that force; the
    /// events themselves stay private, so nothing mutable escapes.
    /// </summary>
    public static List<(string ForceId, eRealm Realm)> ActiveForces(long nowTick)
    {
        var forces = new List<(string ForceId, eRealm Realm)>();
        lock (Sync)
        {
            foreach (ActiveEvent active in Events.Values)
            {
                if (active.ExpiresTick <= nowTick)
                    continue;
                foreach (string forceId in active.Attackers.Keys)
                    forces.Add((forceId, active.AttackerRealm));
                foreach (string forceId in active.Defenders.Keys)
                    forces.Add((forceId, active.DefenderRealm));
            }
        }
        return forces;
    }

    private static int Attendance(ActiveEvent active, eRealm realm, long nowTick) => active.Present.Values
        .Where(entry => entry.Realm == realm && nowTick - entry.Tick <= AttendanceFreshnessMilliseconds && entry.Tick <= nowTick &&
            (entry.Bot == null || entry.Bot.IsAlive && entry.Bot.ObjectState == GameObject.eObjectState.Active &&
                entry.Bot.CurrentRegionID == entry.Region && (active.BattleStarted || FightingAtTarget(active, entry.Bot) ||
                !entry.Bot.InCombat && !entry.Bot.IsMoving && (entry.Bot.Brain as BotBrain)?.HasAggro != true &&
                Vector3.DistanceSquared(new(entry.Bot.X, entry.Bot.Y, entry.Bot.Z), entry.Position) <= AutonomousRvrRally.ArrivalRadius * AutonomousRvrRally.ArrivalRadius)))
        .GroupBy(entry => entry.Force).Sum(group => Math.Min(group.Count(), Participants(active, realm).GetValueOrDefault(group.Key)));

    /// <summary>
    /// Fighting inside the rally-post ring of the target counts as physically there (run 12/13: attackers
    /// fought defenders 2,000-9,500 units from the keep and were not counted because they had left
    /// their posts to fight).
    /// </summary>
    public const int FightingAttendanceRadius = 9_500;

    private static bool FightingAtTarget(ActiveEvent active, GameBot bot) =>
        (bot.InCombat || bot.IsAttacking || (bot.Brain as BotBrain)?.HasAggro == true) &&
        bot.CurrentRegionID == active.Target.RegionId &&
        Vector2.DistanceSquared(new(bot.X, bot.Y), new(active.Target.X, active.Target.Y)) <=
        (float)FightingAttendanceRadius * FightingAttendanceRadius;

    public static bool ProtectsParticipantFromInactivity(GameBot bot, long nowTick)
    {
        if (bot?.IsAutonomousWorldBot != true || !bot.IsAlive ||
            bot.ObjectState != GameObject.eObjectState.Active ||
            !AutonomousObjectiveAssignments.Is(bot, eAutonomousObjectiveKind.RvR)) return false;
        string force = bot.TempProperties.GetProperty<string>("RvrEventForce") ?? $"rvr-{bot.DatabaseID}";
        lock (Sync)
        {
            foreach (var active in Events.Values)
            {
                if (active.ExpiresTick <= nowTick || !Participants(active, bot.Realm).ContainsKey(force)) continue;
                if (active.BattleStarted)
                {
                    // Real combat is intentional participation, even without a kill.
                    if (IsParticipatingInBattleCombat(bot)) return true;
                    // The army may be waiting at its assigned rally post, or a
                    // defender may be holding an interior wall with no current
                    // attacker. Neither is an abandoned travel objective.
                    if (active.Present.TryGetValue(bot.DatabaseID, out var staged) &&
                        staged.Force == force && ReferenceEquals(staged.Bot, bot) &&
                        nowTick >= staged.Tick && nowTick - staged.Tick <= AttendanceFreshnessMilliseconds &&
                        bot.CurrentRegionID == staged.Region &&
                        Vector3.DistanceSquared(new(bot.X, bot.Y, bot.Z), staged.Position) <=
                            AutonomousRvrRally.ArrivalRadius * AutonomousRvrRally.ArrivalRadius)
                        return true;
                    if (IsHoldingSiegeDefense(bot.Realm == active.DefenderRealm, bot.CurrentRegionID == active.Target.RegionId,
                        Vector2.DistanceSquared(new(bot.X, bot.Y), new(active.Target.X, active.Target.Y)),
                        Math.Abs(bot.Z - active.Target.Z))) return true;
                    continue;
                }
                if (active.Present.TryGetValue(bot.DatabaseID, out var present) &&
                    present.Force == force && present.Realm == bot.Realm && ReferenceEquals(present.Bot, bot) &&
                    present.Tick <= nowTick && nowTick - present.Tick <= AttendanceFreshnessMilliseconds &&
                    bot.CurrentRegionID == present.Region &&
                    Vector3.DistanceSquared(new(bot.X, bot.Y, bot.Z), present.Position) <=
                        AutonomousRvrRally.ArrivalRadius * AutonomousRvrRally.ArrivalRadius)
                    return true;
            }
            return IsParticipatingInBattleCombat(bot) && CarrierEvents.Values.Any(entry =>
                entry.ExpiresTick > nowTick && entry.Participants.TryGetValue(bot.Realm, out var forces) && forces.ContainsKey(force));
        }
    }

    private static bool IsParticipatingInBattleCombat(GameBot bot) => bot.InCombat || bot.IsAttacking ||
        bot.Group?.GetMembersInTheGroup().Any(member => member != bot && member.IsAlive &&
            member.CurrentRegionID == bot.CurrentRegionID && bot.IsWithinRadius(member, 2000) &&
            (member.InCombat || member.IsAttacking)) == true;

    public static bool IsHoldingSiegeDefense(bool defender, bool sameRegion, float distanceSquared, int heightDifference) =>
        defender && sameRegion && float.IsFinite(distanceSquared) && distanceSquared >= 0 &&
        distanceSquared <= 3000 * 3000 && heightDifference >= 0 && heightDifference <= 1500;

    public static void ReportAttendance(string targetId, string forceId, eRealm realm, long botId, bool inPosition, long nowTick,
        GameBot bot = null, Vector3 position = default)
    {
        lock (Sync)
        {
            Expire(nowTick);
            if (!Events.TryGetValue(targetId, out var active) ||
                !Participants(active, realm).ContainsKey(forceId)) return;
            if (inPosition) active.Present[botId] = (forceId, realm, nowTick, bot, position, bot?.CurrentRegionID ?? 0);
            else active.Present.Remove(botId);
            if (active.BattleStarted) return;
            // Run 18: the army that marched in (43 mustered, 48 at the posts) then sat at Nottmoor's posts
            // waiting for 85% of the cap (54) while it was whittled down to 19. Owner 2026-10-07 (all RvR, relic and
            // battleground sieges): once the threshold is reached the siege starts, no waiting at the keep. The
            // muster threshold was met before the march, so the army attacks as soon as it reaches the keep.
            // Run 2026-10-13: a straggler that walked in on its own opened Caer Sursbrooke with one attacker present
            // (the column far behind) and the siege was repelled. Posts open it only once most of the army that marched
            // stands there; the march leader's arrival (ReportArmyArrived) still opens it for the whole column.
            if (MarchedArmy(active) && inPosition && realm == active.AttackerRealm &&
                Attendance(active, active.AttackerRealm, nowTick) >= ArrivalQuorum(active.MarchedAttackers))
                StartBattle(active, nowTick, "the marching army reached the keep and attacks at once; defenders and third-realm reinforcements may respond");
            else if (nowTick - active.CreatedTick >= RealmEventPolicy.EarliestAssaultMilliseconds &&
                Ready(active, active.Marching, nowTick))
                StartBattle(active, nowTick, "the attacking force is physically staged; defenders and third-realm reinforcements may respond");
        }
    }

    public static bool TryConsumeRelease(string forceId, long nowTick, out string reason)
    {
        // Called for every solo actor. With no siege, carrier event or pending
        // release there is nothing Expire could end or release, so answer
        // without the layer-wide lock. (Unsynchronized Count reads: a stale
        // zero only defers a brand-new release to the next check.)
        if (Events.Count == 0 && CarrierEvents.Count == 0 && ReleasedForces.Count == 0)
        {
            reason = null;
            return false;
        }
        lock (Sync)
        {
            Expire(nowTick);
            return ReleasedForces.Remove(forceId, out reason);
        }
    }

    /// <summary>Diagnostics: where an assigned member was last seen moving (region 0 = it never reported). Pure.</summary>
    /// <summary>The reason of an RVR_RALLY_DELAY line: members on their way, or released members waiting at the keep for their leader.</summary>
    public static string RallyDelayReason(IEnumerable<long> memberIds, bool waitingAtKeep) => waitingAtKeep
        ? $"Released members {string.Join(",", memberIds)} wait at the frontier keep for their leader; retaining siege assignment"
        : $"Assigned members {string.Join(",", memberIds)} made no approach progress for eight minutes; retaining siege assignment";

    public static string DescribeTravel(long memberId, (string Force, long ProgressTick, double BestDistance, Vector3 Position, ushort Region) travel) =>
        travel.Region == 0 ? $"{memberId}:never-reported" :
        $"{memberId}:r{travel.Region}@{(int)travel.Position.X},{(int)travel.Position.Y} best={(double.IsInfinity(travel.BestDistance) ? "none" : ((int)travel.BestDistance).ToString())}";

    /// <summary>Diagnostics: one group of the army as "force=mustered/assigned[regions]". Pure.</summary>
    private static string DescribeMusterGroup(ActiveEvent active, string force)
    {
        var members = active.Travel.Where(pair => pair.Value.Force == force).Select(pair => pair.Value.Region).ToArray();
        string regions = string.Join(",", members.GroupBy(region => region).OrderBy(group => group.Key)
            .Select(group => $"{(group.Key == 0 ? "never" : "r" + group.Key)}x{group.Count()}"));
        return $"{force}={active.Mustered.Values.Count(entry => entry.Force == force)}/{members.Length}[{regions}]";
    }

    public static void ReportTravel(string targetId, string forceId, long memberId, double distance, bool arrived, long nowTick, GameBot bot = null)
    {
        lock (Sync)
        {
            if (!Events.TryGetValue(targetId, out var active) || active.BattleStarted ||
                !(active.Attackers.ContainsKey(forceId) || active.Defenders.ContainsKey(forceId) || active.ThirdRealm.ContainsKey(forceId))) return;
            if (!active.Travel.TryGetValue(memberId, out var previous))
                previous = (forceId, nowTick, double.PositiveInfinity, default, 0);
            Vector3 position = bot == null ? previous.Position : new(bot.X, bot.Y, bot.Z);
            ushort region = bot?.CurrentRegionID ?? previous.Region;
            // Long multi-region journeys and real horse travel must not look
            // stalled merely because their coordinates are on another map.
            bool moved = bot?.IsAlive == true && (region != previous.Region ||
                Vector3.DistanceSquared(position, previous.Position) >= 256 * 256);
            if (arrived || moved || distance < previous.BestDistance - 128)
                active.Travel[memberId] = (forceId, nowTick, distance, position, region);
            else active.Travel[memberId] = previous;
        }
    }

    /// <summary>
    /// Owner 2026-11-03 (siege rework phase 5): a group wiped out in a siege leaves the event and goes back to patrol (the
    /// regroup at its realm's portal keep is the ordinary one). It keeps no place in the coalition; its patrol lock starts anew,
    /// so it does not at once join again. False when the force is in no event.
    /// </summary>
    public static bool WithdrawWipedForce(string forceId, long nowTick)
    {
        lock (Sync)
        {
            bool found = false;
            foreach (var active in Events.Values)
            {
                if (!(active.Attackers.ContainsKey(forceId) || active.Defenders.ContainsKey(forceId) || active.ThirdRealm.ContainsKey(forceId)))
                    continue;
                found = true;
                active.Attackers.Remove(forceId);
                active.Defenders.Remove(forceId);
                active.ThirdRealm.Remove(forceId);
                active.Slots.Remove(forceId);
                foreach (long id in active.Travel.Where(pair => pair.Value.Force == forceId).Select(pair => pair.Key).ToArray())
                    active.Travel.Remove(id);
                foreach (long id in active.Present.Where(pair => pair.Value.Force == forceId).Select(pair => pair.Key).ToArray())
                    active.Present.Remove(id);
                foreach (long id in active.Mustered.Where(pair => pair.Value.Force == forceId).Select(pair => pair.Key).ToArray())
                    active.Mustered.Remove(id);
                SyncMarchLeaderFlag(active);
                SyncCoalition(active);
                var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
                if (log.IsInfoEnabled) log.Info($"RVR_FORCE_WIPED_WITHDRAWN force={forceId} target={active.TargetId} " +
                    $"battle={active.BattleStarted} attackersLeft={active.Attackers.Values.Sum()}");
            }
            if (found)
            {
                AutonomousRvrPatrolLock.Begin(forceId, nowTick);
            }
            return found;
        }
    }

    public static void RemoveForce(string forceId)
    {
        AutonomousRvrRoamZones.Release(forceId);
        // A bot on its own that gets a group or another task is no longer an ambusher: its rectangle is free for the next.
        if (AutonomousRvrAmbushAreas.TryGetSoloBotId(forceId, out long soloBotId))
            AutonomousRvrAmbushAreas.Release(soloBotId);
        AutonomousRvrPatrolLock.Release(forceId);
        lock (Sync)
        {
            // The force is over: the point its patrol held is not one of its objectives any more (a bot on its own that gets a group and then
            // goes back to roaming may be given another ambush rectangle, and a held point of the old one would send it across the map).
            PatrolHeld.Remove(forceId);
            foreach (var active in Events.Values)
                RemoveForceFromEvent(active, forceId);
            foreach (var active in CarrierEvents.Values)
                foreach (var realm in active.Participants.Values) realm.Remove(forceId);
        }
    }

    /// <summary>Removes one force from an event's participant and muster bookkeeping. Called under Sync.</summary>
    private static void RemoveForceFromEvent(ActiveEvent active, string forceId)
    {
        active.Attackers.Remove(forceId);
        active.Defenders.Remove(forceId);
        active.ThirdRealm.Remove(forceId);
        active.Slots.Remove(forceId);
        foreach (long id in active.Travel.Where(pair => pair.Value.Force == forceId).Select(pair => pair.Key).ToArray())
            active.Travel.Remove(id);
        foreach (long id in active.Present.Where(pair => pair.Value.Force == forceId).Select(pair => pair.Key).ToArray())
            active.Present.Remove(id);
        foreach (long id in active.Mustered.Where(pair => pair.Value.Force == forceId).Select(pair => pair.Key).ToArray())
            active.Mustered.Remove(id);
        SyncMarchLeaderFlag(active);
    }

    public static long CarrierRemainingMilliseconds(string targetId, long nowTick)
    {
        lock (Sync)
            return CarrierEvents.TryGetValue(targetId, out var active) ? Math.Max(0, active.ExpiresTick - nowTick) : 0;
    }

    private static void StartBattle(ActiveEvent active, long nowTick, string reason)
    {
        active.BattleStarted = true;
        active.BattleStartedTick = nowTick;
        active.ExpiresTick = nowTick + (active.Retake ? RetakeBattleMilliseconds : BattleLifetimeMilliseconds);
        RealmEventRecords.Progress(active.TargetId, "Battle", reason,
            active.Attackers.Values.Sum() + active.Defenders.Values.Sum() + active.ThirdRealm.Values.Sum(),
            Attendance(active, active.AttackerRealm, nowTick) + Attendance(active, active.DefenderRealm, nowTick) + Attendance(active, OtherRealm(active), nowTick));
        RealmEventNotices.Queue(active.TargetId, active.AttackerRealm,
            $"The assault on {Place(active.Target.Name)} is advancing. Reinforcements are welcome.");
        RealmEventNotices.Queue(active.TargetId, active.DefenderRealm,
            $"The assault on {Place(active.Target.Name)} has begun! Hold the walls and stand by your realm.");
        if (active.ThirdRealm.Count > 0) RealmEventNotices.Queue(active.TargetId, OtherRealm(active),
            $"The armies at {Place(active.Target.Name)} are committed to battle. Watch their flanks, warbands!");
        string attacker = GlobalConstants.RealmToName(active.AttackerRealm);
        RealmEventNotices.QueueScreen(active.TargetId, active.AttackerRealm, $"Our army has laid siege to {(active.RelicKeep ? "the relic keep " : "")}{Place(active.Target.Name)}!", AnnouncementKind.RvrBattleground);
        RealmEventNotices.QueueScreen(active.TargetId, active.DefenderRealm, $"{Place(active.Target.Name)} is under siege by {attacker}!", AnnouncementKind.RvrBattleground);
        RealmEventNotices.QueueScreen(active.TargetId, OtherRealm(active),
            $"{attacker} has laid siege to {GlobalConstants.RealmToName(active.DefenderRealm)}'s {(active.RelicKeep ? "relic keep " : "")}{Place(active.Target.Name)}.", AnnouncementKind.RvrBattleground);
        var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
        // Owner 2026-12-02: the defender/third-realm attendance at the instant the battle starts is not a useful
        // signal (defense is recruited after it), so keep only the attackers' presence here.
        if (log.IsInfoEnabled) log.Info($"RVR_SIEGE_STARTED target={active.TargetId} reason=\"{reason}\" " +
            $"presentAttackers={Attendance(active, active.AttackerRealm, nowTick)}");
    }

    // Expire runs from many places on every bot's turn; deadlines are minutes long, so twice a second is plenty
    // (28 MB of iterators and closures in a 30 s allocation trace, 2026-10-17).
    public const long ExpireIntervalMilliseconds = 500;
    private static long _lastExpireTick = long.MinValue;

    /// <summary>
    /// True while the last live-clock pass is under <see cref="ExpireIntervalMilliseconds"/> old. Before the first pass
    /// (<c>long.MinValue</c>) <c>now - last</c> overflowed to a negative number, so every live call returned early and
    /// muster deadlines, the march after them, repels and the four-hour cap never ran on the live clock (found by
    /// stefanrows/OfflineDAoC 0.345.0).
    /// </summary>
    public static bool ExpireThrottled(long nowTick, long lastTick) =>
        lastTick != long.MinValue && nowTick >= lastTick && nowTick - lastTick < ExpireIntervalMilliseconds;

    /// <summary>
    /// Siege rework phase 1: keeps the coalition list in line with the attacking groups and says what changed. The organizer is
    /// the first group the event ever had (the one that opened it); a group that left is replaced as leader by the next in
    /// joining order. No movement depends on it yet.
    /// </summary>
    private static void SyncCoalition(ActiveEvent active)
    {
        var changes = active.Coalition.Reconcile(active.Attackers
            .Where(pair => pair.Value >= AutonomousRvrCoalition.MinimumGroupMembers).Select(pair => pair.Key));
        if (changes.Count == 0) return;
        var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
        if (!log.IsInfoEnabled) return;
        foreach (var (kind, group) in changes)
        {
            string marker = kind switch
            {
                AutonomousRvrCoalition.Change.Joined => active.Coalition.Count == 1 || active.Coalition.Leader == group
                    ? "RVR_COALITION_FORMED" : "RVR_COALITION_JOINED",
                AutonomousRvrCoalition.Change.Left => "RVR_COALITION_LEFT",
                _ => "RVR_COALITION_PROMOTED",
            };
            log.Info($"{marker} target={active.TargetId} group={group} groups={active.Coalition.Count} " +
                     $"bots={active.Attackers.Values.Sum()} leader={active.Coalition.Leader}");
        }
    }

    private static void Expire(long nowTick)
    {
        // Only the live clock is throttled; a caller asking about another moment (tests step time by a millisecond) runs.
        if (nowTick == GameLoop.GameLoopTime)
        {
            long last = System.Threading.Interlocked.Read(ref _lastExpireTick);
            if (ExpireThrottled(nowTick, last))
                return;
            if (System.Threading.Interlocked.CompareExchange(ref _lastExpireTick, nowTick, last) != last)
                return;
        }
        // Owner 2026-12-03: a player-started defense is not kept alive for four hours by an absent
        // player. If nothing has damaged the keep or its guards for fifteen minutes, let it end.
        foreach (var active in Events.Values.Where(entry => entry.DefenseReaction &&
                     nowTick - Math.Max(entry.LastPressureTick,
                         KeepCombatPressure.GetValueOrDefault(entry.TargetId)) >= PlayerDefenseInactivityMilliseconds).ToArray())
        {
            EndEvent(active, nowTick, "Siege defended: no activity at the keep for 15 minutes");
        }

        foreach (var active in Events.Values)
        {
            SyncCoalition(active);
            if (!RealmEventBanter.ReminderDue(active.BattleStarted, active.PreparationNoticeSent, active.ExpiresTick - nowTick)) continue;
            active.PreparationNoticeSent = true;
            RealmEventNotices.Queue(active.TargetId, active.AttackerRealm, RealmEventBanter.SiegeReminder(Place(active.Target.Name), false));
            RealmEventNotices.Queue(active.TargetId, active.DefenderRealm, RealmEventBanter.SiegeReminder(Place(active.Target.Name), true));
            if (active.ThirdRealm.Count > 0) RealmEventNotices.Queue(active.TargetId, OtherRealm(active),
                $"The armies at {Place(active.Target.Name)} have about twenty minutes left to muster. Keep watch for an opening, scouts.");
        }
        foreach (var active in Events.Values.Where(entry => !entry.Marching && nowTick >= entry.MusterDeadlineTick).ToArray())
        {
            if (active.RaidId != null)
            {
                DecideRaidMusterDeadline(active, nowTick);
                continue;
            }
            // Run 15: the 20-minute deadline sent 21 of 64 to Caer Erasleigh while the rest were still on the
            // road (medallions, frontier teleporter); too few to ever start the battle. A thin muster waits
            // once more, ten minutes, for the army that is genuinely on its way.
            int gathered = MusterAttendance(active, nowTick);
            bool allGroups = active.RelicKeep || active.Forced || active.Retake || AllAssignedGroupsMustered(active, nowTick);
            // Owner 2026-11-10: the retake after a player's capture also waits for its army, up to five extensions of five minutes.
            bool mayExtend = active.Retake ? active.MusterExtensions < RetakeMusterExtensions :
                active.RelicKeep ? active.MusterExtensions < RelicMusterExtensions : active.MusterExtensions < MusterExtensionsMilliseconds.Length;
            long extension = active.Retake ? RetakeMusterExtensionMilliseconds :
                active.RelicKeep ? RelicMusterExtensionMilliseconds : mayExtend ? MusterExtensionsMilliseconds[active.MusterExtensions] : 0;
            if (mayExtend && (!allGroups || gathered < RealmEventPolicy.DynamicStartThreshold(active.RelicKeep, true) || !MusterViable(active)))
            {
                active.MusterExtended = true;
                active.MusterExtensions++;
                active.MusterDeadlineTick = nowTick + extension;
                active.ExpiresTick = Math.Max(active.ExpiresTick, active.MusterDeadlineTick + RealmEventPolicy.RecruitmentMilliseconds);
                var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
                if (log.IsInfoEnabled) log.Info($"RVR_MUSTER_EXTENDED target={active.TargetId} mustered={gathered} " +
                    $"needed={RealmEventPolicy.DynamicStartThreshold(active.RelicKeep, true)} minutes={extension / 60_000} extension={active.MusterExtensions}");
                continue;
            }
            if (!active.Retake && !active.Forced && !MusterViable(active))
            {
                EndEvent(active, nowTick, $"Rally failed: {gathered} attackers of {active.Mustered.Values.Select(entry => entry.Force).Distinct(StringComparer.Ordinal).Count()} groups gathered, " +
                    $"fewer than {MinimumArmy} bots or {AutonomousRvrCoalition.MinimumGroups} groups");
                continue;
            }
            if (!allGroups)
            {
                EndEvent(active, nowTick, $"Rally failed: not every assigned group reached the border keep " +
                    $"({gathered} attackers, {active.Mustered.Values.Select(entry => entry.Force).Distinct(StringComparer.Ordinal).Count()} of " +
                    $"{active.Attackers.Count} groups)");
                continue;
            }
            GiveMarchOrder(active, nowTick, active.RelicKeep || active.Forced || active.Retake
                ? "muster deadline reached; marching with the attackers gathered"
                : "all assigned groups mustered by the deadline");
        }
        // Owner 2026-12-07: a raid on a leg has left the keep on purpose; the raid core owns its end and deadlines.
        foreach (var active in Events.Values.Where(entry => entry.BattleStarted && !entry.DefenseReaction && entry.RaidLeg == null).ToArray())
        {
            // Only an army that reached the keep and was then driven off: a battle can begin before its attackers
            // arrive (continuous assault, deadline start), and an army still on the road is not repelled.
            if (Attendance(active, active.AttackerRealm, nowTick) > 0) { active.AttackersLastSeenTick = nowTick; continue; }
            if (active.AttackersLastSeenTick > 0 && nowTick - active.AttackersLastSeenTick >= RepelMilliseconds)
                EndEvent(active, nowTick, $"Siege defended: no attacker reached the keep for {RepelMilliseconds / 60_000} minutes", active.DefenderRealm);
        }
        foreach (var active in Events.Values.Where(entry => entry.ExpiresTick <= nowTick && entry.RaidLeg == null).ToArray())
        {
            if (active.BattleStarted)
                EndEvent(active, nowTick, active.DefenseReaction ? "Siege defended: four-hour defense response expired" : "Siege defended: four-hour battle timer expired");
            else if (Ready(active, true, nowTick))
                StartBattle(active, nowTick, "preparation deadline reached with a viable attacking force");
            else
                EndEvent(active, nowTick, "Rally failed: insufficient physical attackers at the one-hour deadline");
        }
        if (nowTick >= _nextStragglerSweep)
        {
            _nextStragglerSweep = nowTick + 10_000;
            foreach (var active in Events.Values.Where(entry => !entry.BattleStarted).ToArray())
            foreach (var stalled in active.Travel.Where(pair => nowTick - pair.Value.ProgressTick >= StragglerTimeoutMilliseconds)
                         .GroupBy(pair => pair.Value.Force).ToArray())
            {
                // Missing members remain assigned so they can reinforce the
                // deadline-started battle. Keep bounded diagnostics, not eviction.
                // Owner 2026-11-13: a released member that waits at its keep for the leader makes no progress either, and its last
                // report is from before it died; it is told apart, with where it stands now.
                var waiting = stalled.Where(pair => AutonomousBotRegistry.TryGet(pair.Key, out GameBot bot) && bot.WaitingAtFrontierKeep).ToArray();
                var travelling = stalled.Except(waiting).ToArray();
                foreach (var member in stalled)
                    active.Travel[member.Key] = member.Value with { ProgressTick = nowTick };
                var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
                if (travelling.Length > 0 && log.IsInfoEnabled)
                    log.Info($"RVR_RALLY_DELAY target={active.TargetId} force={stalled.Key} reason=\"{RallyDelayReason(travelling.Select(pair => pair.Key), false)}\" " +
                             $"where=\"{string.Join(" ", travelling.Select(pair => DescribeTravel(pair.Key, pair.Value)))}\"");
                if (waiting.Length > 0 && log.IsInfoEnabled)
                    log.Info($"RVR_RALLY_DELAY target={active.TargetId} force={stalled.Key} reason=\"{RallyDelayReason(waiting.Select(pair => pair.Key), true)}\" " +
                             $"where=\"{string.Join(" ", waiting.Select(pair => DescribeTravel(pair.Key, AutonomousBotRegistry.TryGet(pair.Key, out GameBot bot) ? pair.Value with { Position = new(bot.X, bot.Y, bot.Z), Region = bot.CurrentRegionID } : pair.Value)))}\"");
            }
            foreach (var active in Events.Values.Where(entry => !entry.BattleStarted && !entry.Marching && nowTick >= entry.NextMusterStatusTick).ToArray())
            {
                active.NextMusterStatusTick = nowTick + 60_000;
                var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
                if (log.IsInfoEnabled) log.Info($"RVR_MUSTER_STATUS target={active.TargetId} mustered={active.Mustered.Count} " +
                    $"groups=\"{string.Join(" ", active.Attackers.Keys.Select(force => DescribeMusterGroup(active, force)))}\"");
            }
        }
        foreach (var entry in CarrierEvents.Where(pair => pair.Value.ExpiresTick <= nowTick).ToArray())
        {
            foreach (eRealm realm in entry.Value.Participants.Keys)
                RealmEventNotices.Queue(entry.Key, realm, $"The hunt for {CarrierTargets.GetValueOrDefault(entry.Key)?.Name ?? "the relic"} has run out of time. The hunters stand down.");
            RealmEventRecords.Finish(entry.Key, "Timed out", "Relic hunt: its time ran out.");
            foreach (string force in entry.Value.Participants.Values.SelectMany(realm => realm.Keys))
                ReleasedForces[force] = "Relic hunt ended: its time ran out";
            CarrierEvents.Remove(entry.Key);
            CarrierTargets.Remove(entry.Key);
            ChaseRegions.Remove(entry.Key);
            Cooldowns[entry.Key] = nowTick + TargetCooldownMilliseconds;
        }
    }

    /// <summary>
    /// The realm record of a siege that was neither captured nor defended, named by why it ended (owner 2026-10-29: it
    /// read "Ended (unconfirmed)", nearly always because the keep stopped being a target, e.g. another realm took it).
    /// </summary>
    public static string SiegeEndOutcome(string reason) =>
        reason?.StartsWith("Siege objective is no longer available") == true ? "Ended: keep no longer a target" :
        reason?.Contains("four-hour") == true || reason?.Contains("timer") == true ? "Timed out" :
        string.IsNullOrWhiteSpace(reason) ? "Ended" : "Ended: " + reason.Split(':', '.')[0].Trim();

    private static void EndEvent(ActiveEvent active, long nowTick, string reason, eRealm winner = eRealm.None)
    {
        foreach (eRealm realm in new[] { active.AttackerRealm, active.DefenderRealm, OtherRealm(active) })
            RealmEventNotices.Queue(active.TargetId, realm, RealmEventBanter.SiegeOutcome(Place(active.Target.Name),
                realm == active.DefenderRealm, reason.StartsWith("Siege defended"), reason.StartsWith("Rally failed"), winner, realm));
        RealmEventRecords.Finish(active.TargetId, reason.StartsWith("Rally failed") ? "Failed rally" : reason.StartsWith("Keep captured") ? "Captured" :
            reason.StartsWith("Siege defended") ? reason.Contains("expired") ? "Defended (timeout)" : "Defended" : SiegeEndOutcome(reason), reason,
            active.Attackers.Values.Sum() + active.Defenders.Values.Sum() + active.ThirdRealm.Values.Sum());
        // Owner 2026-12-07: a raid's groups go back through the raid core (outside this lock), not the siege release.
        // Owner 2026-12-09: its reinforcements are not the raid core's: they are released here, as at the end of a siege.
        foreach (string force in EndReleases(active.RaidId != null, active.Attackers.Keys, active.Defenders.Keys, active.ThirdRealm.Keys,
                     active.RaidReinforcements))
            ReleasedForces[force] = reason;
        if (active.RaidId != null)
            RaidLifecycle.QueueEnd(active.RaidId, active.RaidSuccess, reason);
        ClearMarchLeader(active);
        Events.Remove(active.TargetId);
        Cooldowns[active.TargetId] = nowTick + TargetCooldownMilliseconds;
        // Owner 2026-11-01: the gap of the realm runs from the end of its attempt, whichever way it ended; owner 2026-11-12: any automatic assault counts, a retake too.
        // Owner 2026-11-29: only a conquest updates the alternation frontier; a retake leaves the next conquest frontier as it was.
        if (!active.DefenseReaction && !active.Forced)
            AutonomousRvrCampaign.RecordConquest(active.AttackerRealm, nowTick,
                active.Conquest && !active.Target.IsRelicKeep ? active.Target.RegionId : (ushort?)null);
        var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
        if (log.IsInfoEnabled) log.Info($"RVR_EVENT_ENDED target={active.TargetId} reason=\"{reason}\"");
        int defendersAssigned = active.DefendersEver.Count > 0 ? active.DefendersEver.Values.Sum() : active.Defenders.Values.Sum();
        int thirdAssigned = active.ThirdRealmEver.Count > 0 ? active.ThirdRealmEver.Values.Sum() : active.ThirdRealm.Values.Sum();
        if (log.IsInfoEnabled && (defendersAssigned > 0 || thirdAssigned > 0 ||
            active.DefenderContacts.Count > 0 || active.ThirdRealmContacts.Count > 0))
        {
            long startTick = active.BattleStartedTick > 0 ? active.BattleStartedTick : active.CreatedTick;
            long firstDefender = active.DefenderFirstContactTick > 0 && startTick > 0
                ? Math.Max(0, active.DefenderFirstContactTick - startTick) / 1000 : -1;
            long firstThird = active.ThirdRealmFirstContactTick > 0 && startTick > 0
                ? Math.Max(0, active.ThirdRealmFirstContactTick - startTick) / 1000 : -1;
            log.Info($"RVR_DEFENSE_SUMMARY target={active.TargetId} defendersAssigned={defendersAssigned} " +
                     $"defenderContacts={active.DefenderContacts.Count} firstDefenderSeconds={firstDefender} " +
                     $"thirdAssigned={thirdAssigned} thirdContacts={active.ThirdRealmContacts.Count} " +
                     $"firstThirdSeconds={firstThird}");
        }
    }

    /// <summary>
    /// Run 7 (2026-10-14): a relic siege forced on Dun Dagda got no attackers at all, because Midgard's warbands were
    /// already committed to an automatic siege of Dun Crauchon that had not begun. A forced siege takes over such a
    /// rally: its warbands are recorded as the forced siege's attackers and muster for it instead.
    /// </summary>
    private static void SupersedeAutomaticSieges(ActiveEvent forced, long nowTick)
    {
        foreach (ActiveEvent active in Events.Values.Where(active => active != forced && !active.Forced && !active.DefenseReaction &&
                     !active.BattleStarted && active.AttackerRealm == forced.AttackerRealm).ToArray())
        {
            foreach (var (force, members) in active.Attackers)
                if (forced.Attackers.Values.Sum() + members <= Capacity(forced)) forced.Attackers[force] = members;
            int moved = active.Attackers.Count;
            RealmEventRecords.Finish(active.TargetId, "Superseded", $"A forced siege of {forced.Target.Name} took this rally's army",
                active.Attackers.Values.Sum() + active.Defenders.Values.Sum() + active.ThirdRealm.Values.Sum());
            // Its defenders and third realm go back to their own choices (not released: nothing ended for them).
            ClearMarchLeader(active);
            Events.Remove(active.TargetId);
            Cooldowns[active.TargetId] = nowTick + TargetCooldownMilliseconds;
            var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
            if (log.IsInfoEnabled)
                log.Info($"RVR_EVENT_SUPERSEDED target={active.TargetId} by={forced.TargetId} warbands={moved}");
        }
    }

    private static bool TryJoin(Dictionary<string, int> participants, Force force, int cap)
    {
        if (participants.Values.Sum() - participants.GetValueOrDefault(force.GroupId) + force.MemberCount > cap)
            return false;
        participants[force.GroupId] = force.MemberCount;
        return true;
    }

    private static int AssaultPressure(Force force, LiveObjective objective) =>
        objective.EnemyCount * 4 + objective.GuardStrength * 2 + objective.ClosedDoors * 3 - force.MemberCount * 2;

    private static bool OnCooldown(string targetId, long nowTick) => Cooldowns.TryGetValue(targetId, out long until) && until > nowTick;

    private static bool TryJoinCarrier(LiveObjective carrier, Force force, long nowTick, double roll)
    {
        // Owner 2026-11-12: a bot on its own never escorts or intercepts a relic either; only a group formed beforehand.
        if (!MayJoinEventAsForce(force.MemberCount)) return false;
        // Owner 2026-12-07 (C5c, b): a theft opens a chase for the robbed realm only; no escort, no third realm.
        string carrierId = carrier.Id;
        if (!CarrierEvents.TryGetValue(carrierId, out var active) ||
            !active.Participants.TryGetValue(force.Realm, out Dictionary<string, int> realmParticipants))
            return false;
        CarrierTargets[carrierId] = carrier;
        if (!realmParticipants.ContainsKey(force.GroupId) &&
            !ShouldJoinActiveEvent(force, realmParticipants.Values.Sum(), RelicChaseCap, true, false, roll))
            return false;
        return TryJoin(realmParticipants, force, RelicChaseCap);
    }

    private static void Cleanup(long nowTick, IReadOnlyCollection<LiveObjective> objectives)
    {
        Expire(nowTick);
        foreach (LiveObjective carrier in objectives.Where(o => o.IsRelicCarrier && CarrierEvents.ContainsKey(o.Id)))
            CarrierTargets[carrier.Id] = carrier;
        foreach (ActiveEvent active in Events.Values)
        {
            if (objectives.Any(target => target.Id == active.TargetId && target.UnderAttack))
            {
                if (!active.AttackObserved)
                {
                    active.AttackObserved = true;
                    RealmEventNotices.Queue(active.TargetId, active.DefenderRealm,
                        $"{Place(active.Target.Name)} is under attack! Available warbands can reinforce the defenders.");
                    RealmEventNotices.Queue(active.TargetId, OtherRealm(active),
                        $"Fighting has broken out at {Place(active.Target.Name)}. There is an opportunity to intervene.");
                }
                // The marching army striking the keep starts the siege once most of the army that marched is
                // there (ArrivalQuorum, as at the rally posts). Run 17 (2026-10-17): the first bot of Albion's column
                // to hit Caer Berkstead's guards opened the siege with 1 attacker present, and a relic army that
                // fights its way in piecemeal is what falls to the keep's guards. Incidental combat before the
                // march still cannot start it.
                if (!active.BattleStarted && (MarchedArmy(active) &&
                        Attendance(active, active.AttackerRealm, nowTick) >= ArrivalQuorum(active.MarchedAttackers) ||
                        active.Marching && !active.DefenseReaction &&
                        nowTick - active.CreatedTick >= RealmEventPolicy.EarliestAssaultMilliseconds && Ready(active, true, nowTick)))
                    StartBattle(active, nowTick, "the marching army's attack on the keep has begun");
            }
        }
        // Each caller supplies only objectives it can reach, not an authoritative
        // world inventory. An absent row cannot cancel another force's expedition.
        foreach (string id in Events.Where(pair => pair.Value.ExpiresTick <= nowTick ||
                     objectives.Any(target => target.Id == pair.Key && target.OwningRealm != pair.Value.DefenderRealm))
                     .Select(pair => pair.Key).ToArray())
        {
            var changed = objectives.FirstOrDefault(target => target.Id == id && target.OwningRealm != Events[id].DefenderRealm);
            EndEvent(Events[id], nowTick, changed == null ? "Siege objective is no longer available" : "Keep captured: ownership changed",
                changed?.OwningRealm ?? eRealm.None);
        }
        foreach (string id in Cooldowns.Where(pair => pair.Value <= nowTick).Select(pair => pair.Key).ToArray())
            Cooldowns.Remove(id);
        foreach (var key in Avoided.Where(pair => pair.Value <= nowTick).Select(pair => pair.Key).ToArray())
            Avoided.Remove(key);
        foreach (string id in CarrierEvents.Where(pair => pair.Value.ExpiresTick <= nowTick)
                     .Select(pair => pair.Key).ToArray())
        {
            RealmEventRecords.Finish(id, "Timed out", "Relic event expired during objective cleanup.");
            foreach (string force in CarrierEvents[id].Participants.Values.SelectMany(realm => realm.Keys))
                ReleasedForces[force] = "Relic captured or event no longer available";
            CarrierEvents.Remove(id);
            CarrierTargets.Remove(id);
            ChaseRegions.Remove(id);
            Cooldowns[id] = nowTick + TargetCooldownMilliseconds;
        }
    }

    public static bool IsForceCommitted(string forceId, long nowTick)
    {
        if (string.IsNullOrWhiteSpace(forceId))
            return false;
        lock (Sync)
            return Events.Values.Any(active => active.ExpiresTick > nowTick &&
                       (active.Attackers.ContainsKey(forceId) || active.Defenders.ContainsKey(forceId) ||
                        active.ThirdRealm.ContainsKey(forceId))) ||
                   CarrierEvents.Values.Any(active => active.ExpiresTick > nowTick &&
                       active.Participants.Values.Any(realm => realm.ContainsKey(forceId)));
    }

    public static bool IsPlayerDefenseResponse(string targetId, long nowTick)
    {
        if (string.IsNullOrWhiteSpace(targetId)) return false;
        lock (Sync)
            return Events.TryGetValue(targetId, out var active) && active.ExpiresTick > nowTick &&
                (active.DefenseReaction || !string.IsNullOrEmpty(active.PlayerAccount));
    }

    public static bool IsTargetActive(string targetId, long nowTick)
    {
        if (string.IsNullOrWhiteSpace(targetId))
            return false;
        // Defense and the third realm patrol an rvr-roam- anchor while their event lives under rvr-keep-.
        string eventTarget = targetId.StartsWith("rvr-roam-", StringComparison.Ordinal)
            ? $"rvr-keep-{targetId.Substring("rvr-roam-".Length)}"
            : targetId;
        lock (Sync)
            return (Events.TryGetValue(eventTarget, out ActiveEvent active) && active.ExpiresTick > nowTick) ||
                   (CarrierEvents.TryGetValue(eventTarget, out var carrier) && carrier.ExpiresTick > nowTick);
    }

    public static void EndTarget(string targetId, long nowTick, eRealm winner = eRealm.None)
    {
        if (string.IsNullOrWhiteSpace(targetId))
            return;
        lock (Sync)
        {
            if (Events.TryGetValue(targetId, out var active))
            {
                EndEvent(active, nowTick, "Keep captured: siege ended", winner);
                // Owner 2026-10-07: when a player takes the keep, the realm that lost it comes back once to retake it.
                if (active.DefenseReaction && winner != eRealm.None && winner == active.AttackerRealm)
                    StartRetake(active, winner, nowTick);
            }
            string carrierName = CarrierTargets.GetValueOrDefault(targetId)?.Name ?? "The relic";
            if (CarrierEvents.TryGetValue(targetId, out var escort))
            {
                foreach (eRealm realm in escort.Participants.Keys)
                    RealmEventNotices.Queue(targetId, realm, winner == eRealm.None
                        ? $"The hunt for {carrierName} is over."
                        : realm == winner ? $"{carrierName} is safe in our shrine again! The hunt is over."
                        : $"{GlobalConstants.RealmToName(winner)} has mounted {carrierName} in its shrine. The hunt is over.");
            }
            bool removed = CarrierEvents.Remove(targetId, out var carrier);
            if (removed) RealmEventRecords.Finish(targetId, "Ended", $"Relic Hunt: {carrierName}; mounted, recovered or carried through its portal.");
            CarrierTargets.Remove(targetId);
            ChaseRegions.Remove(targetId);
            if (removed)
                foreach (string force in carrier.Participants.Values.SelectMany(realm => realm.Keys))
                    ReleasedForces[force] = "Relic captured: event ended";
            if (removed)
                Cooldowns[targetId] = nowTick + TargetCooldownMilliseconds;
        }
    }

    /// <summary>
    /// Owner 2026-12-07 (C5c, b): a relic left a shrine in a thief's hands. The robbed realm hunts the carrier (at most
    /// RelicChaseCap bots, RelicChaseMilliseconds) until it is mounted, recovered or carried out of the region (its portal).
    /// The defenders of a siege at that relic keep join the hunt at once: a relic raid keeps its own event and goes on
    /// with its legs; any other siege of the keep ends with the theft.
    /// </summary>
    public static void StartRelicChase(string keepId, string carrierId, eRealm robbed, LiveObjective carrierAnchor, long nowTick,
        string keepName = null)
    {
        if (robbed is not (eRealm.Albion or eRealm.Midgard or eRealm.Hibernia) || carrierAnchor == null)
            return;
        lock (Sync)
        {
            var hunters = new Dictionary<string, int>(StringComparer.Ordinal);
            if (keepId != null && Events.TryGetValue(keepId, out var active) && active.DefenderRealm == robbed)
            {
                foreach (var defender in active.Defenders)
                    hunters[defender.Key] = defender.Value;
                active.Defenders.Clear();
                if (active.RaidId == null)
                    EndEvent(active, nowTick, "Relic taken: the siege ended", active.AttackerRealm);
            }
            CarrierEvents[carrierId] = (nowTick + RelicChaseMilliseconds, new() { [robbed] = hunters });
            CarrierTargets[carrierId] = carrierAnchor;
            ChaseRegions[carrierId] = carrierAnchor.RegionId;
            Cooldowns.Remove(carrierId);
            string place = string.IsNullOrWhiteSpace(keepName) ? "a relic keep" : keepName;
            RealmEventNotices.Queue(carrierId, robbed, $"{carrierAnchor.Name} has been stolen! Hunt down the thief before they reach their portal.");
            RealmEventRecords.Begin(carrierId, carrierAnchor.Name, "Relic", GlobalConstants.RealmToName(robbed),
                $"Relic Hunt: {carrierAnchor.Name} taken from {place}; {GlobalConstants.RealmToName(robbed)} hunts the carrier.");
            RealmEventRecords.Progress(carrierId, "Battle", $"Relic Hunt: {carrierAnchor.Name} from {place}",
                hunters.Values.Sum(), 0);
        }
    }

    /// <summary>Owner 2026-12-07 (C5c): when a chase ends without a mount; carrier: realm and region, null when nobody carries. Pure.</summary>
    public static bool RelicChaseEnds(eRealm robbed, ushort chaseRegion, eRealm? carrierRealm, ushort carrierRegion) =>
        carrierRealm.HasValue && (carrierRealm.Value == robbed || carrierRegion != chaseRegion);

    /// <summary>Ends the hunts whose relic its own realm took back or whose thief left the region. Coordinator pulse, outside locks.</summary>
    public static void PulseRelicChases(long nowTick)
    {
        var relics = RelicMgr.GetRelics().Select(relic => (Id: RelicCarrierTargetId(relic), relic.CurrentCarrier)).ToArray();
        var ended = new List<string>();
        lock (Sync)
            foreach (var (id, carrier) in relics)
                if (CarrierEvents.TryGetValue(id, out var chase) && ChaseRegions.TryGetValue(id, out ushort region) &&
                    RelicChaseEnds(chase.Participants.Keys.FirstOrDefault(), region, carrier?.Realm, (ushort)(carrier?.CurrentRegionID ?? 0)))
                    ended.Add(id);
        foreach (string id in ended)
            EndTarget(id, nowTick);
    }

    public static string RelicCarrierTargetId(GameRelic relic)
    {
        return relic == null ? string.Empty : $"rvr-relic-carrier-{(int)relic.OriginalRealm}-{(int)relic.RelicType}";
    }
}
