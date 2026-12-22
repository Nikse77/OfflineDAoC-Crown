using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.ServerRules;
using DOL.GS.Spells;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>
    /// Executes persistent playerbot goals entirely in the live world. Planning
    /// is deliberately infrequent; ordinary NPC movement, combat and spell code
    /// remain authoritative between planning decisions.
    /// </summary>
    public sealed partial class AutonomousWorldBotController
    {
        private const int CampCellSize = 4200;
        // Source-empty CapnBry zones are rebuilt from live NPCs.  Their live
        // clusters are intentionally smaller than the ordinary 4,200-unit
        // catalog cell so two nearby spawns cannot be averaged into a wall,
        // river, or empty ground between them.
        private const int SourceEmptyCampCellSize = 1500;
        // PvE camp and non-roam arrival; an rvr-roam- objective uses the
        // own/enemy reach radius (250/500) from AutonomousRvrEventLayer instead.
        private const int CampArrivalRadius = 1250;
        private const int ImmediateTargetSearchRadius = 2600;
        // Search the local camp rather than one database spawn point. Dungeon
        // candidates still pass the floor/wall line-of-sight gate below, so a
        // larger outdoor scan never targets through a dungeon wall or floor.
        private const int TargetSearchRadius = 5000;
        private const int DungeonBlockerRadius = 1450;
        private const int ZonePointArrivalRadius = 190;
        private const int EmptyCampReplanMilliseconds = 75_000;
        private const int DarknessFallsSoloRespawnHoldMilliseconds = 240_000;
        private const int EmptyGroupCampRoamMilliseconds = 180_000;
        private const int RouteStallReplotMilliseconds = 12_000;
        private const int RouteRecoveryAttemptsBeforeNewGoal = AutonomousRouteRecoveryPolicy.MaximumLocalAttempts;
        private static readonly Logger Log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly LogRateLimiter DiagnosticLog = new();
        // Owner 2026-11-22: handled pull/defense retries log once per group or bot and window.
        private const long DiagnosticWindowMilliseconds = 10 * 60_000;
        private static readonly object ZonePointLock = new();
        private static DbZonePoint[] _zonePoints;
        // Keep one bot from repeatedly selecting a transition endpoint that
        // just failed from its current surface. A failed local approach must
        // never quarantine the same capital gate for every other bot.
        private static readonly ConcurrentDictionary<string, long> FailedZonePointUntil = new();
        private const long FailedZonePointQuarantineMilliseconds = 10 * 60_000;

        private CampDestination _camp;
        private CampDestination _restingCamp;
        private long _campStartedTick;
        private long _emptyCampSinceTick;
        private string _reportedEmptySharedCampId = string.Empty;
        private long _nextPlanTick;
        private long _nextMeetupPlanTick;
        private long _nextTargetSearchTick;
        // The ranged-pull check before the camp point has its own throttle. It used to share _nextTargetSearchTick with WorkCamp:
        // whenever the check ran and declined (no firing point in reach, the five minutes of ordinary pulls after failed ranged
        // pulls), it re-armed the throttle, WorkCamp found it closed on every turn and returned without pulling, and the party
        // stood at its camp (2026-10-29: seven bots 30 minutes with no kill, five more 3 minutes and counting).
        private long _nextRangedPullCheckTick;
        private long _nextFailedTargetRoutePruneTick;
        private long _nextCampSearchFloorStepTick;
        private readonly Dictionary<ushort, AutonomousCampTargetRouteChecks.FailedTargetRoute> _failedTargetRoutes = new();
        private long _nextFailedSavageMeleePullPruneTick;
        private readonly Dictionary<ushort, long> _failedSavageMeleePullTargets = new();
        private GameNPC _savageMeleePullTarget;
        private string _savageMeleePullCampId = string.Empty;
        private string _savageMeleePullAssignmentId = string.Empty;
        private Group _savageMeleePullGroup;
        private Vector3 _savageMeleePullLastPosition;
        private int _savageMeleePullLastDistance;
        private int _savageMeleePullTargetHealth;
        private long _savageMeleePullLastAttackTick;
        private long _savageMeleePullLastAttackedTick;
        private long _savageMeleePullStartedTick;
        private long _savageMeleePullProgressTick;
        private bool _savageMeleePullRetried;
        // 3,020 of the first live run's archer pull timeouts stood 299-300 units
        // from the target: inside the native NPC bow "melee" distance
        // (melee range + half a second of movement), outside the bot's own.
        private const int ArcherStallMeleeDistance = 450;
        private const int ArcherMeleeFallbackMilliseconds = 20_000;
        private object _pullWatchCastHandler;
        private long _pullWatchCastSinceTick;
        private const string PendingSavageMeleePullHandoffKey = "AutonomousSavageMeleePullHandoff";
        private const string FailedSavageMeleePullHandoffKey = "AutonomousFailedSavageMeleePullHandoff";
        private readonly record struct PendingSavageMeleePullHandoff(GameNPC Target, Group Group,
            string AssignmentId, long AttackTick, long AttackedTick, int TargetHealth);
        private readonly record struct FailedSavageMeleePullHandoff(ushort TargetId, ushort RegionId,
            Group Group, string AssignmentId, long RetryAfterTick);
        private long _nextMoveOrderTick;
        private long _nextDarknessFallsEvacuationProbeTick;
        private Vector3 _lastDarknessFallsEvacuationPosition;
        private long _lastDarknessFallsEvacuationProgressTick;
        private long _nextStatusSaveTick;
        private long _nextStableCheckTick;
        private AutonomousStableRoutePlanner.Choice _pendingStableChoice;
        private bool _pendingStablePortalRide;
        private bool _connectedPortalRideSearchFoundNoChoice;
        private string _meetupHorseFailedGroupId = string.Empty;
        private AutonomousCapitalTransit.Plan _capitalTransit;
        private string _capitalTransitAssignment;
        private string _capitalTransitGroup;
        private string _capitalTransitPhase;
        private Vector3 _pendingStableWaypoint;
        private readonly Dictionary<GameStableMaster, long> _failedBoardingMasters = new();
        private readonly Dictionary<GameTrainer, long> _failedTrainerAnchors = new();
        private readonly AutonomousStableSourceQuarantine _stableSourceQuarantine = new();
        private Vector3 _pathSegmentOrigin;
        private AutonomousZoneBoundaryRouting.Step? _resolvedBoundaryStep;
        private Zone _resolvedBoundaryZone;
        // The last seam step handed out for the current goal and how many times the next one took it back (see IsReversal).
        private AutonomousZoneBoundaryRouting.Step? _lastSeamStep;
        private Vector3 _lastSeamGoal;
        private long _lastSeamStepTick;
        private int _seamReversals;
        public const int MaximumSeamReversals = 3;
        private Vector3? _patrolDestination;
        // RvR uses the same collision-safe/stable/zone route machinery as PvE,
        // but never treats the destination as a monster camp.
        private CampDestination _rvrDestination;
        private FrontierKeepTargetCache _frontierKeepTargetCache;
        private bool _rvrSharedEvent;
        private long _nextSiegeCombatAttendanceTick;
        public const int SiegeCombatAttendanceRadius = 9_500;

        /// <summary>Owner 2026-12-04: the frontier keep this objective is about. The closed-door
        /// rule follows this keep, so the portal keep where the army musters and every other keep
        /// on the road keep the shared routes. Resolved once per target keep and region.</summary>
        internal AbstractGameKeep FrontierKeepTarget
        {
            get
            {
                if (_rvrDestination is not { } destination ||
                    !IsFrontierKeepObjectiveId(destination.Id, destination.RegionId))
                    return null;
                FrontierKeepTargetCache cache = _frontierKeepTargetCache;
                if (cache != null && cache.Id == destination.Id && cache.RegionId == destination.RegionId)
                    return cache.Keep;
                AbstractGameKeep keep = GetRallyKeep(destination.Id);
                if (keep == null || keep.Region != destination.RegionId || keep.IsPortalKeep)
                    return null;
                _frontierKeepTargetCache = new FrontierKeepTargetCache(destination.Id, destination.RegionId, keep);
                return keep;
            }
        }

        /// <summary>Owner 2026-12-03: true while the bot (or its group leader) is working on a
        /// frontier keep objective. Owner 2026-12-04: the keep is resolved, so ordinary travel and
        /// the muster at the portal keep do not use the door rule.</summary>
        internal bool IsFrontierKeepObjective => FrontierKeepTarget != null;

        public static bool IsFrontierKeepObjectiveId(string id, ushort regionId) =>
            !string.IsNullOrEmpty(id) && id.StartsWith("rvr-keep-", StringComparison.Ordinal) &&
            int.TryParse(id.AsSpan("rvr-keep-".Length), out _) &&
            !BattlegroundBrackets.IsBattlegroundRegion(regionId);

        /// <summary>
        /// A siege participant fighting at the keep (inside the rally-post ring) is physically there.
        /// Presence was only reported at a bot's own rally post outside combat: run 12's Albion army
        /// fought Midgard's defenders 2,000-6,000 units from Arvakr Faste and counted 0 present.
        /// </summary>
        private void ReportSiegeCombatAttendance(GameBot bot, long nowTick)
        {
            if (!_rvrSharedEvent || _rvrDestination == null || nowTick < _nextSiegeCombatAttendanceTick ||
                !_rvrDestination.Id.StartsWith("rvr-keep-", StringComparison.Ordinal) ||
                bot.CurrentRegionID != _rvrDestination.RegionId ||
                Distance(bot.X, bot.Y, _rvrDestination.X, _rvrDestination.Y) > SiegeCombatAttendanceRadius)
                return;
            _nextSiegeCombatAttendanceTick = nowTick + 2_000 + bot.ObjectID % 500;
            string forceId = _groupDirective?.IsDynamic == true ? _groupDirective.GroupId : $"rvr-{bot.DatabaseID}";
            AutonomousRvrEventLayer.ReportAttendance(_rvrDestination.Id, forceId, bot.Realm, bot.DatabaseID, true, nowTick,
                bot, new(bot.X, bot.Y, bot.Z));
        }
        private Vector3? _rvrApproachDestination;
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<(int KeepId, bool Own), byte> _loggedRoamAnchors = new();
        private bool _soloRvrBorderStaged;
        private bool _soloRvrResting;
        private Vector3? _soloRvrStagingPoint;
        private AutonomousRvrStaging.BorderKeep? _soloRvrBorderKeep;
        private int _observedDeathCount = -1;
        private int _deathDifficultySteps;
        private int _recentSoloDeathsWithoutExperience;
        private long _lastSoloDeathTick;
        private long _experienceAtLastSoloDeath;
        private int _levelAtLastSoloDeath;
        private long _soloDeathRecoveryUntilTick;
        private bool _recoverAfterSoloDeath;
        private readonly Dictionary<string, long> _recentFailedSoloCamps = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, long> _recentFailedSoloTargets = new(StringComparer.OrdinalIgnoreCase);
        private Vector3 _lastRoutePosition;
        private long _lastRouteProgressTick;
        private int _routeStallReplans;
        private Vector3? _issuedRouteDestination;
        private Vector3? _routeRecoveryWaypoint;
        private float _routeRecoveryBaselineDistance = -1f;
        private ushort _lastTerminalRouteFailureRegion;
        private Vector3 _lastTerminalRouteFailurePosition;
        private long _lastTerminalRouteFailureTick;
        private int _terminalRouteFailuresInPocket;
        private bool _nudgeActive;
        private int _nudgeAttempt;
        private long _nudgeNextTick;
        private long _nudgeStartedTick;
        private Vector3 _nudgeAnchor;
        private ushort _nudgeAnchorRegion;
        private Vector3 _nudgeDestination;
        private float _nudgeBaselineDistance = -1f;
        private Vector3 _nudgeExhaustedDestination;
        private long _nudgeExhaustedUntil;
        private bool _routeInterruptedByCombat;
        private bool _recoverBeforeNextCampTarget;
        private ConColor? _lastEngagedCon;
        private string _lastFailedCampId = string.Empty;
        private string _lastFailedTargetName = string.Empty;
        private AutonomousBotGroupCoordinator.Directive _groupDirective;
        private Group _observedGroup;
        private long _pullHoldSinceTick, _pullHoldLastTick, _nextPullHoldTraceTick;
        private long _pullerFollowSinceTick, _pullerFollowLastTick, _nextPullerFollowTraceTick;
        private long _dyeStandSinceTick, _dyeStandLastTick;
        private long _nextDarknessFallsLeaderReturnLog;
        private const int DyeStandGiveUpMilliseconds = 60_000;
        private long _nextGroupPulseTick;
        private string _activeDynamicGroupId = string.Empty;
        private bool _regroupRouteCleared;
        // Owner 2026-11-02: a leader that released at a frontier keep holds the party there until its living comrades
        // have gathered around it. The clock is bounded so one unreachable comrade cannot pin the warband for ever.
        private long _frontierKeepGatheredSince;
        private long _lastFetchTick, _lastFetchMemberId;
        private GameTrainer _trainingTrainer;
        private long _nextTrainingDecisionTick;
        private string _observedObjectiveAssignmentId = string.Empty;
        private GameNPC _serviceNpc;
        private int[] _campLevelScratch = new int[16];
        private readonly AutonomousServiceReachability.ApproachFailures _serviceApproachFailures = new();
        private eWorldServiceKind? _serviceKind;
        private long _nextServiceSearchTick;
        private long _nextRvrReleaseCheckTick;
        private Vector3? _verifiedApproachTarget;
        private Vector3? _verifiedApproachPoint;
        private Zone _verifiedApproachZone;
        private int _verifiedApproachRadius;
        // Negative cache: the same unresolvable approach from the same spot is
        // not re-searched (dozens of navmesh queries) on every brain turn.
        private Vector3? _failedApproachTarget;
        private Vector3 _failedApproachFrom;
        private Zone _failedApproachZone;
        private int _failedApproachRadius;
        private long _failedApproachUntilTick;

        private sealed record CampDestination(
            string Id,
            string MonsterName,
            string ZoneName,
            ushort RegionId,
            int X,
            int Y,
            int Z,
            int LiveMobCount,
            bool IsDungeon,
            bool IsFrontier,
            ConColor? FallbackMaximumCon = null,
            int TargetLevel = 0);

        private sealed record FrontierKeepTargetCache(string Id, ushort RegionId, AbstractGameKeep Keep);

        private sealed record CampCatalogCell(
            string Id,
            string MonsterName,
            string ZoneName,
            ushort RegionId,
            int X,
            int Y,
            int Z,
            int[] Levels,
            int LiveMobCount,
            Zone Zone,
            bool IsDungeon,
            bool IsFrontier,
            bool NeedsProjection = true,
            eRealm DarknessFallsWing = eRealm.None,
            float DarknessFallsAlbionDistance = float.PositiveInfinity,
            float DarknessFallsMidgardDistance = float.PositiveInfinity,
            float DarknessFallsHiberniaDistance = float.PositiveInfinity);

        private static CampCatalogCell[] _campCatalog = [];

        private long _nextPocketCheckTick;
        private long _nextDungeonGuardTick;
        private static long _nextPocketNudgeLog;

        /// <summary>
        /// A bot standing in a listed walled-off pocket (navmesh/pockets.json) is put on the nearest real floor at once.
        /// 2026-10-16: Vindsaul Faste's one-unit sliver at 704633,738032 sits 26 units from the courtyard floor; bots stepped
        /// onto it, then every route from it failed (242 stable approaches to Ulufgar since 10/09, raid hub routes, ~600 ms
        /// of route recovery each) before a later escape moved them off.
        /// </summary>
        private static bool TryLeaveListedPocket(GameBot bot, out bool inPocket)
        {
            inPocket = false;
            if (!bot.IsAlive || bot.InCombat || bot.IsOnStableMasterRoute || bot.CurrentZone is not Zone zone ||
                !AutonomousZonePockets.Contains(zone.ID, bot.X, bot.Y, bot.Z))
                return false;
            inPocket = true;
            if (!AutonomousNavigationSurface.TryNearestWalkableFloor(PathfindingProvider.Instance, zone,
                    new Vector3(bot.X, bot.Y, bot.Z), 600, out Vector3 floor, leavePocket: true) ||
                !bot.MoveInRegion(bot.CurrentRegionID, (int)floor.X, (int)floor.Y, (int)floor.Z, bot.Heading, true))
                return false;
            bot.StopMovingOnPath();
            if (GameLoop.GameLoopTime >= _nextPocketNudgeLog)
            {
                _nextPocketNudgeLog = GameLoop.GameLoopTime + 10_000;
                Log.Info($"AUTONOMOUS_POCKET_NUDGE bot={bot.Name} id={bot.DatabaseID} region={bot.CurrentRegionID} " +
                         $"to={(int)floor.X},{(int)floor.Y},{(int)floor.Z}");
            }
            return true;
        }

        public bool Tick(BotBrain brain)
        {
            using var _section = NavQueryProfile.Section("Brain.WorldController");
            GameBot bot = brain?.BotBody;
            if (bot?.IsAutonomousWorldBot != true || bot.IsTemporaryGroupHelper || bot.IsPlayerLedGroup)
                return false;

            try
            {
                long nowTick = GameLoop.GameLoopTime;
                if (nowTick >= _nextPocketCheckTick)
                {
                    _nextPocketCheckTick = nowTick + 5_000 + bot.ObjectID % 1_000;
                    if (TryLeaveListedPocket(bot, out bool stillInPocket))
                        return true;
                    // A pocket with no real floor within reach: the normal escape handles it; do not re-search every 5 s.
                    if (stillInPocket) _nextPocketCheckTick = nowTick + 60_000;
                }
                // Owner 2026-11-01: a level-50 RvR bot patrols the frontiers (regions 1, 100 and 200) and has no business
                // in a dungeon. What brought them in was a dungeon camp (the level-50 group dungeon preference), so the
                // camp chooser no longer offers one; this is the net for anything that still ends up inside - a saved
                // camp surviving a restart, or a route planned before the rule existed.
                if (nowTick >= _nextDungeonGuardTick)
                {
                    _nextDungeonGuardTick = nowTick + 2_000 + bot.ObjectID % 500;
                    if (AutonomousRvrDungeonGuard.ShouldReturnToFrontier(AutonomousObjectiveAssignments.KindFor(bot),
                            bot.CurrentRegionID) &&
                        AutonomousRvrLogin.TryGetPoint(bot.Realm, bot.PersistentRecord?.BotId ?? 0,
                            out ushort homeRegion, out Vector3 homePoint))
                    {
                        Log.Warn($"RVR_DUNGEON_DIVERSION bot={bot.Name} id={bot.DatabaseID} level={bot.Level} " +
                                 $"realm={GlobalConstants.RealmToName(bot.Realm)} from={bot.CurrentRegionID}:{bot.X},{bot.Y},{bot.Z} " +
                                 $"to={homeRegion}:{(int)homePoint.X},{(int)homePoint.Y},{(int)homePoint.Z} " +
                                 $"activity=\"{bot.PersistentRecord?.Activity}\" zone=\"{bot.CurrentZone?.Description}\"");
                        bot.CurrentRegionID = homeRegion;
                        bot.X = (int)homePoint.X;
                        bot.Y = (int)homePoint.Y;
                        bot.Z = (int)homePoint.Z;
                        _camp = null;
                        _rvrDestination = null;
                        _rvrApproachDestination = null;
                        _patrolDestination = null;
                        _pendingStableChoice = null;
                        ReleaseOwnedSiegeRams(bot);
                        return true;
                    }
                }
                // A solo siege force is released at most a couple of seconds
                // after its event ends; no need to take the event lock each turn.
                if (bot.Group == null && nowTick >= _nextRvrReleaseCheckTick)
                {
                    _nextRvrReleaseCheckTick = nowTick + 2_000;
                    if (AutonomousRvrEventLayer.TryConsumeRelease($"rvr-{bot.DatabaseID}", nowTick, out string eventReason))
                        AutonomousObjectiveAssignments.BeginSoloAfterGroupTask(bot, eventReason);
                }
                if (_observedGroup != bot.Group || nowTick >= _nextGroupPulseTick)
                {
                    // Owner 2026-12-03: a new autonomous group is the authority; forget the solo task before its pulse.
                    // Battleground squads run their own party state and are left alone here.
                    if (_observedGroup != bot.Group && bot.Group != null &&
                        !AutonomousBattlegroundSquads.Owns(bot.Group))
                        ResetSoloStateForGroupJoin(bot);
                    _observedGroup = bot.Group;
                    _groupDirective = AutonomousBotGroupCoordinator.Pulse(bot);
                    _nextGroupPulseTick = nowTick + 1_500 + bot.ObjectID % 500;
                }
                string assignmentId = bot.PersistentRecord?.ObjectiveAssignmentId ?? string.Empty;
                if (!string.Equals(_observedObjectiveAssignmentId, assignmentId, StringComparison.Ordinal))
                {
                    AutonomousGoalDiagnostics.End(bot, GoalAttemptEnd.Reassigned, "Objective assignment changed");
                    ReleaseOwnedSiegeRams(bot);
                    // A solo siege force leaves its event with its RvR task. It used to keep the slot:
                    // run 10 counted 44 Hibernian "attackers" of Caer Erasleigh that were grinding PvE.
                    if (!AutonomousObjectiveAssignments.Is(bot, eAutonomousObjectiveKind.RvR))
                        AutonomousRvrEventLayer.RemoveForce($"rvr-{bot.DatabaseID}");
                    _observedObjectiveAssignmentId = assignmentId;
                    _keepPlanning = null; _keepTravelPoints = null; _keepTravelKey = null;
                    _keepTravelLastPosition = null;
                    AutonomousBotParking.SetPausable(bot, false);
                    ResetTownIdle();
                    _camp = null;
                    _rvrDestination = null;
                    _rvrApproachDestination = null;
                    bot.TempProperties.RemoveProperty(AutonomousFrontierTransport.RequestKey);
                    bot.TempProperties.RemoveProperty("RvrSupplying");
                    _frontierPorter = null;
                    _nextPorterSearch = 0;
                    _soloRvrBorderStaged = false;
                    _soloRvrStagingPoint = null;
                    _soloRvrBorderKeep = null;
                    _campStartedTick = 0;
                    _emptyCampSinceTick = 0;
                    _patrolDestination = null;
                    _pendingStableChoice = null;
                    // A teleporter trip planned for the old task is not this one's (known issues #4: 1 in 30 trips failed;
                    // 2026-10-16, 152 of 566 failures were bots that planned a trip alone and were then led off by a group).
                    ClearTownPort();
                    _nextPlanTick = 0;
                    if (!bot.IsOnStableMasterRoute)
                    {
                        bot.StopMovingOnPath();
                        bot.StopMoving();
                    }
                }
                if (_groupDirective?.IsDynamic == true &&
                    !string.Equals(_activeDynamicGroupId, _groupDirective.GroupId, StringComparison.Ordinal))
                {
                    // Group assignment supersedes the bot's private task at
                    // once.  No stale solo destination survives matchmaking.
                    _activeDynamicGroupId = _groupDirective.GroupId;
                    AutonomousGoalDiagnostics.End(bot, GoalAttemptEnd.GroupChanged, "Joined a new autonomous group");
                    // Owner 2026-11-03: "WaitingAtFrontierKeep va resettato quando un bot entra in un nuovo gruppo": a wait
                    // for the leader of an earlier party (or for none) means nothing to the new one.
                    if (_groupDirective.ObjectiveKind == eAutonomousObjectiveKind.RvR)
                        AutonomousBotGroupCoordinator.ResetRvrAfterGroupExit(bot, "Joined a new autonomous group");
                    // The party is the force now; a solo siege reservation must not outlive it.
                    AutonomousRvrEventLayer.RemoveForce($"rvr-{bot.DatabaseID}");
                    _camp = null;
                    _campStartedTick = 0;
                    _emptyCampSinceTick = 0;
                    _patrolDestination = null;
                    _pendingStableChoice = null;
                    ClearTownPort();
                    _nextPlanTick = 0;
                    // A new group assignment changes the destination after the
                    // current authoritative ticket leg. It must not make a rider
                    // jump off mid-route.
                    if (!bot.IsOnStableMasterRoute)
                    {
                        bot.StopMovingOnPath();
                        bot.StopMoving();
                    }
                    if (bot.PersistentRecord != null)
                        bot.PersistentRecord.CurrentCampId = string.Empty;
                }
                else if (_groupDirective?.IsDynamic != true && _activeDynamicGroupId.Length > 0)
                {
                    // A disbanded bot chooses new independent work instead of
                    // silently continuing the former party's shared camp.
                    _activeDynamicGroupId = string.Empty;
                    AutonomousGoalDiagnostics.End(bot, GoalAttemptEnd.GroupChanged, "Autonomous group disbanded");
                    _camp = null;
                    _campStartedTick = 0;
                    _emptyCampSinceTick = 0;
                    _patrolDestination = null;
                    _pendingStableChoice = null;
                    ClearTownPort();
                    _nextPlanTick = 0;
                }
                ObserveDeaths(bot);
                TrackStanding(bot);

                // Every autonomous return uses the same navmesh controller,
                // even before a casualty has propagated into group metadata.
                // Owner 2026-11-02: "chi fa release resta SEMPRE al portale! SEMPRE! finché il capo non va a
                // riprenderlo". A frontier casualty keeps its return until the leader is inside the pickup radius:
                // handing it over sends it marching the whole frontier to the objective on its own, which is how a
                // released member was found alone on the road between the border keep and the sieged keep.
                bool frontierCasualty = false;
                // Owner 2026-11-02: the wait at the portal keep is a state now, not the return flag alone. A pass with no
                // group directive - exactly what happens while the session is rebuilt after a wipe - used to clear the
                // return and send the released member off down the frontier on its own.
                eAutonomousObjectiveKind currentDuty = _groupDirective?.ObjectiveKind ??
                    AutonomousObjectiveAssignments.KindFor(bot);
                // Owner 2026-11-02: "i controlli vanno fatti sul fatto che è un bot rvr in un gruppo rvr". The duty read
                // from the transient directive alone is not enough: right after a wipe the session is rebuilt, the
                // directive is empty for a tick and a released leader walks off the keep talking about the bindstone
                // ("i woke at the bindstone. Hold the road; I will return on foot"). So an RvR bot, or the member of an
                // RvR party, keeps the frontier wait.
                bool rvrPartyMember = currentDuty == eAutonomousObjectiveKind.RvR ||
                                      AutonomousObjectiveAssignments.KindFor(bot) == eAutonomousObjectiveKind.RvR ||
                                      bot.Group?.LivingLeader is GameBot partyLeader &&
                                      AutonomousObjectiveAssignments.KindFor(partyLeader) == eAutonomousObjectiveKind.RvR;
                // Owner 2026-11-27: a battleground party's wait at its portal keep belongs to
                // AutonomousBattlegroundSquads, not to the frontier. Clearing it here every pass made a released
                // member walk off alone and logged a fake frontier pickup each turn.
                bool battlegroundWait = bot.WaitingAtFrontierKeep &&
                    AutonomousBattlegroundSquads.IsBattlegroundWaitMarked(bot.BattlegroundWaitSinceTick,
                        bot.BattlegroundWaitFromRelease) &&
                    AutonomousBattlegroundSquads.OwnsWait(AutonomousBattlegroundSquads.Owns(bot.Group),
                        bot.Group == null,
                        AutonomousObjectiveAssignments.Is(bot, eAutonomousObjectiveKind.Battleground));
                if (bot.WaitingAtFrontierKeep && !rvrPartyMember && !battlegroundWait)
                    bot.CompleteFrontierPickup("duty-changed");
                _frontierKeepGatheredSince = bot.WaitingAtFrontierKeep ? _frontierKeepGatheredSince : 0;
                // Owner 2026-11-02: "IsReturningAfterRelease non c'entra con le dinamiche rvr". An RvR casualty is decided
                // by the frontier wait and the distance from the leader, never by that generic return flag.
                frontierCasualty = !battlegroundWait &&
                                   (bot.WaitingAtFrontierKeep || rvrPartyMember && !ReleasedMemberInReach(bot));
                if (!bot.IsPlayerLedGroup && !frontierCasualty)
                    bot.HandOverReleaseReturnToGroup();
                if (_groupDirective?.Phase != "Regrouping")
                    _regroupRouteCleared = false;

                if (!battlegroundWait && (!bot.IsAlive || bot.IsReturningAfterRelease || bot.WaitingAtFrontierKeep))
                {
                    ClearSavageMeleePull();
                    bot.TempProperties.RemoveProperty(PendingSavageMeleePullHandoffKey);
                    // Owner 2026-11-02: "un membro che fa release aspetta dove sta che il leader sia a tiro (2000
                    // unità?) e lo raggiunge per rientrare in formazione". Until then it waits where it reappeared;
                    // once the leader is inside the radius it hands the journey back and follows in formation.
                    // A leader that released at the keep is the last of its group to fall, so it holds the party there
                    // until the living comrades have gathered around it: it does not march off and let them trail after
                    // it one at a time ("sono partiti uno alla volta").
                    bool pickedUp = bot.WaitingAtFrontierKeep && IsLivingLeader(bot)
                        ? ComradesGatheredAtTheKeep(bot)
                        : (bot.IsReturningAfterRelease || bot.WaitingAtFrontierKeep) && ReleasedMemberInReach(bot);
                    // Owner 2026-11-03: a member that entered a NEW party after its wait was cleared (AUTONOMOUS_RVR_STATE_RESET)
                    // but whose leader is not inside the pickup radius (another frontier, or too far) used to stay here for the
                    // whole meetup: nobody fetches a bot that is no longer waiting at the keep. Run of 2026-11-03 06:15: Ingaenrun
                    // stood at the Emain keep for three successive Midgard parties, 20 minutes each, and every one of them
                    // failed its meetup with "Every invited member missed the meetup deadline". The release return is handed
                    // back so the normal pass takes it to the meetup (a frontier crossing included).
                    bool leaderCannotCome = !pickedUp && bot.IsAlive && bot.IsReturningAfterRelease && !bot.WaitingAtFrontierKeep &&
                                            !bot.IsPlayerLedGroup && !ReleasedMemberInReach(bot) &&
                                            bot.Group?.LivingLeader is GameBot newLeader && newLeader != bot && newLeader.IsAlive;
                    if (leaderCannotCome)
                    {
                        Log.Info($"RVR_RELEASED_MEMBER_FREED bot=\"{bot.Name}\" id={bot.DatabaseID} region={bot.CurrentRegionID} " +
                                 $"leader=\"{bot.Group.LivingLeader.Name}\" leaderRegion={bot.Group.LivingLeader.CurrentRegionID} " +
                                 $"group={bot.Group.GetHashCode()}");
                        bot.HandOverReleaseReturnToGroup();
                    }
                    if (pickedUp)
                    {
                        bot.CompleteFrontierPickup();
                        bot.HandOverReleaseReturnToGroup();
                    }
                    else if (!leaderCannotCome)
                    {
                        // Owner 2026-12-13: the wait is a physical hold, not a label (Theaenbeth walked 19,500 units away).
                        bot.HoldAtFrontierKeep();
                        if (frontierCasualty)
                            SetStatus(bot, "Waiting at the frontier keep for the leader",
                                _groupDirective?.SharedGoal,
                                "Released at the portal; waiting for the leader to come for it");
                        return false;
                    }
                }

                AcceptSavageMeleePullHandoff(brain, bot);
                ClearStaleCast(bot);
                // A selected Savage pull can have aggro without a landed blow.
                // Observe it before the normal combat return so a failed melee
                // approach cannot preserve the same untouched target forever.
                if (ObserveSavageMeleePull(brain, bot))
                    return true;

                if (_rvrSharedEvent && _rvrDestination != null && _groupDirective?.Disbanding != true)
                    AutonomousRvrEventLayer.ReportTravel(_rvrDestination.Id,
                        _groupDirective?.GroupId ?? $"rvr-{bot.DatabaseID}", bot.DatabaseID,
                        double.PositiveInfinity, false, nowTick, bot);

                // A ticket ride is an uninterrupted world route. Resolve it
                // before ordinary combat/rest logic so the rider cannot peel
                // off the horse because an NPC happened to notice it.
                if (HandleStableTravel(bot))
                    return true;

                // Shared dungeons are RvR areas even when the bot's durable
                // assignment is PvE. Only opponents actually present inside
                // the local awareness radius are considered; no human player
                // or enemy bot is selected through global knowledge.
                if (TryEngageSharedDungeonOpponent(brain, bot))
                    return false;

                // Native siege damage sets the operator's combat timer. That
                // alone must not hand control back to the ordinary melee FSM
                // after the first shot. Real incoming aggro still wins.
                if (!brain.HasAggro && !bot.IsAttacking && !bot.IsCasting &&
                    AutonomousObjectiveAssignments.Is(bot,eAutonomousObjectiveKind.RvR) && BotSiegeRuntime.HoldingPosition(bot))
                    return ExecuteRvr(brain,bot);

                // Owner 2026-12-05: a crew at the engine only works the engine; the group
                // defends it. A crew still walking to the ram keeps its personal defense.
                if (AutonomousObjectiveAssignments.Is(bot,eAutonomousObjectiveKind.RvR) &&
                    AutonomousSiegeJobs.IsSiegeOperator(bot))
                {
                    bool atEngine = AutonomousSiegeOwnership.All(bot).Length > 0;
                    if (atEngine)
                    {
                        bot.StopAttack();
                        bot.TargetObject = null;
                        brain.ClearAggroList();
                        brain.FSM.SetCurrentState(eFSMStateType.IDLE);
                    }
                    if (TryRunSiegeJob(bot)) return true;
                    if (atEngine && AutonomousSiegeJobs.IsSiegeOperator(bot)) return true;
                }

                bool postCombatRecovery = BotRestRecovery.NeedsOrContinuesRest(bot) && !BotRestRecovery.BlocksRest(bot);
                if (brain.HasAggro || (bot.InCombat && !postCombatRecovery) || bot.IsAttacking)
                {
                    if (_camp != null && _groupDirective?.IsDynamic != true)
                        _recoverBeforeNextCampTarget = true;

                    // Combat temporarily owns movement. Preserve the actual
                    // travel destination, but discard any short wall-detour so
                    // the canonical route is replotted once combat ends.
                    if (!_routeInterruptedByCombat && _issuedRouteDestination.HasValue)
                    {
                        _routeInterruptedByCombat = true;
                        _routeRecoveryWaypoint = null;
                        bot.StopMoving();
                        bot.ForcePathReplot();
                    }
                    if (bot.TargetObject is GameLiving target)
                        SetStatus(bot, $"Fighting {target.Name}", GoalText(), $"Engaged level {target.EffectiveLevel} {target.Name}", target.Name);
                    ReportSiegeCombatAttendance(bot, nowTick);
                    return false;
                }

                if (RetireStaleDarknessFallsGoalAndEvacuate(bot))
                    return true;

                // Roadside combat pauses the entire formation. Once it ends,
                // every member holds while the coordinator waits for the whole
                // party to reach full resources. Attack events still run above
                // this gate and wake recovery immediately.
                // Defense above remains authoritative. A member safely outside
                // must finish a committed portal crossing, not rest outside
                // while its tank (or a corpse needing resurrection) is inside.
                if (AutonomousBotGroupCoordinator.IsCompletingDungeonEntry(bot, _groupDirective) &&
                    (!bot.IsCasting || BotSongTwistPolicy.HasMobileSongCast(bot)))
                    return TravelAcrossRegions(bot);

                if (_groupDirective?.IsDynamic == true &&
                    AutonomousBotGroupCoordinator.ShouldPauseForGroupPullRecovery(_groupDirective.Phase,
                        _groupDirective.GroupCombatActive, _groupDirective.RecoveringBetweenPulls,
                        _groupDirective.ObjectiveKind == eAutonomousObjectiveKind.RvR) &&
                    (AutonomousRealmRaid.GetView(bot.Group) == null ||
                     _groupDirective.Leader?.CurrentRegionID == bot.CurrentRegionID && bot.GetDistanceTo(_groupDirective.Leader) <= 1800))
                {
                    // PvE pauses around one defensive pull. RvR combat is not
                    // a puller/assist encounter: each available member must be
                    // allowed through to its own nearby enemy acquisition.
                    bool distributeRvrCombat = _groupDirective.ObjectiveKind == eAutonomousObjectiveKind.RvR &&
                                               _groupDirective.GroupCombatActive;
                    if (!distributeRvrCombat && !AutonomousRvrEventLayer.IsBattleForce(_groupDirective.GroupId, nowTick))
                        return HandleGroupCombatAndRecovery(brain, bot, _groupDirective);
                }

                if (_recoverAfterSoloDeath)
                {
                    if (_groupDirective?.IsDynamic == true ||
                        !AutonomousObjectiveAssignments.Is(bot, eAutonomousObjectiveKind.SoloPve))
                        _recoverAfterSoloDeath = false;
                    else if (HoldSoloDeathRecovery(bot))
                        return true;
                }

                // Keep a camp's recovery session across AI turns. Clearing it on
                // every tick restarts the pose and loses recovery-to-full. Only
                // an obsolete camp's sit state is stale; routing below also wakes
                // the bot when movement actually takes over.
                bool recoveringAtCurrentCamp = _camp != null && ReferenceEquals(_restingCamp, _camp);
                bool battlegroundPortalRest = _battlegroundPortalResting &&
                    BattlegroundBrackets.IsBattlegroundRegion(bot.CurrentRegionID) &&
                    AutonomousObjectiveAssignments.Is(bot, eAutonomousObjectiveKind.Battleground);
                // Owner 2026-12-04: the in-field recovery of a regrouping battleground squad is
                // started by FollowBattlegroundSquad; without this exemption the generic wake
                // below cleared it every AI turn, so the bot stood and sat again and the
                // regeneration timers restarted before a tick (Cathal's crowded field fights).
                bool battlegroundRegroupRest =
                    BattlegroundBrackets.IsBattlegroundRegion(bot.CurrentRegionID) &&
                    AutonomousObjectiveAssignments.Is(bot, eAutonomousObjectiveKind.Battleground) &&
                    AutonomousBattlegroundSquads.IsRegrouping(bot);
                if (!battlegroundPortalRest)
                    _battlegroundPortalResting = false;

                // Owner 2026-12-06: HoldSoloRvrRecovery starts its rest after this
                // generic wake. Without the flag the next AI turn stood the bot up and
                // the following one sat it down again, restarting every regeneration
                // timer. The flag is kept only while the same solo RvR recovery is
                // still resting, in its realm, alone, stationary and out of combat.
                bool soloRvrRest = _soloRvrResting && bot.IsRecoveryResting &&
                    AutonomousRecoveryWakePolicy.IsSoloRvrRestEligible(
                        AutonomousObjectiveAssignments.Is(bot, eAutonomousObjectiveKind.RvR),
                        grouped: bot.Group != null,
                        moving: bot.IsMoving,
                        restBlocked: BotRestRecovery.BlocksRest(bot),
                        hostileTarget: bot.HasHostileTarget);
                if (!soloRvrRest)
                    _soloRvrResting = false;

                if (AutonomousRecoveryWakePolicy.ShouldWakeRecovery(bot.IsRecoveryResting, recoveringAtCurrentCamp,
                    _dungeonRouteResting, battlegroundPortalRest, battlegroundRegroupRest,
                    _groupDirective?.Phase == "Regrouping", _townIdleUntilUtc.HasValue, soloRvrRest))
                    bot.WakeRecoveryRest();

                if (bot.IsCasting && !BotSongTwistPolicy.HasMobileSongCast(bot))
                    return true;

                if (HandleRealmRaidStableTravel(bot))
                    return true;

                if (TryReturnFromForeignFrontier(bot))
                    return true;

                if (HandleCapitalTransit(bot))
                    return true;

                if (AutonomousRealmRaid.GetTravelView(bot) is { Muster: false } expedition &&
                    TravelRealmExpedition(bot, expedition)) return true;

                // Custody outlives an ordinary timed task. Finish the physical
                // return before matchmaking can send a carrier to PvE/services.
                if (GameRelic.IsPlayerCarryingRelic(bot))
                    return ExecuteRvr(brain, bot);

                if (_groupDirective?.IsDynamic == true && _groupDirective.Camp == null &&
                    _groupDirective.Phase == "Choosing group target" && _camp != null)
                {
                    AutonomousGoalDiagnostics.End(bot, GoalAttemptEnd.GroupChanged, "Group size changed; choosing a suitable target");
                    _camp = null;
                    _nextPlanTick = 0;
                }
                // Siege membership is independent of town/full-party attendance.
                // Ordinary PvE and uncommitted roaming formations are unchanged.
                if (AutonomousObjectiveAssignments.Is(bot, eAutonomousObjectiveKind.RvR) && bot.Level == 50)
                {
                    string eventForce = _groupDirective?.IsDynamic == true ? _groupDirective.GroupId : $"rvr-{bot.DatabaseID}";
                    // Owner 2026-11-02: "La scelta la fa il capo. Solo lui calcola la destinazione. e i componenti del
                    // gruppo la ereditano." The whole chain - candidate list, event-layer plan, choice and frontier pin -
                    // runs for the living leader only, and the party is told once, after all of it (PublishRvrOrder).
                    // Owner 2026-11-26: at the end of an RvR event the party returns to the border keep; the leader chooses no
                    // new event or patrol until every member is back (ReturnToBorderKeep). Without this gate the review is normally
                    // overdue when the event ends, and ChooseRvrDestination could register the party in a new event before reunion.
                    if (LeadsRvrParty(bot) && _rvrDestination == null && nowTick >= _nextRvrPlanReview &&
                        _groupDirective?.Disbanding != true &&
                        !AutonomousBotGroupCoordinator.IsReturningToBorderKeep(bot))
                    {
                        _nextRvrPlanReview = nowTick + 90_000;
                        _rvrDestination = ChooseRvrDestination(bot);
                        PublishRvrOrder(bot, _rvrDestination);
                    }
                    if (AutonomousRvrEventLayer.IsEventForce(eventForce, nowTick))
                        return ExecuteRvr(brain, bot);
                }
                if (_groupDirective?.IsDynamic == true && _groupDirective.Phase == "Regrouping" &&
                    !AutonomousRvrEventLayer.IsEventForce(_groupDirective.GroupId, nowTick))
                    return HandleRecoveryRegroup(brain, bot);
                if (_groupDirective?.IsDynamic == true &&
                    AutonomousBotGroupCoordinator.IsAssemblyPhase(_groupDirective.Phase) &&
                    !(_groupDirective.ObjectiveKind == eAutonomousObjectiveKind.RvR &&
                      AutonomousRvrEventLayer.IsEventForce(_groupDirective.GroupId, nowTick)))
                {
                    // A wipe/no-show resize invalidates the old shared
                    // camp even when the group ID itself has not changed.
                    if (_camp != null)
                    {
                        AutonomousGoalDiagnostics.End(bot, GoalAttemptEnd.GroupChanged, "Group assembling for a fresh shared goal");
                        _camp = null;
                        _nextPlanTick = 0;
                        if (bot.PersistentRecord != null)
                            bot.PersistentRecord.CurrentCampId = string.Empty;
                    }
                    // Meetup overhaul: the leader of a forming PvE party picks the camp now, so the
                    // party meets at the safe town nearest it and every member travels at once.
                    if (_groupDirective.Leader == bot && _groupDirective.Phase == "Leader staging" &&
                        _groupDirective.ObjectiveKind == eAutonomousObjectiveKind.GroupPve && _hasCampCatalog &&
                        nowTick >= _nextMeetupPlanTick)
                    {
                        _nextMeetupPlanTick = nowTick + 30_000;
                        SelectCamp(bot);
                        AutonomousBotGroupCoordinator.SharedCamp planned = _camp != null ? ToSharedCamp(_camp) : null;
                        if (_camp != null)
                        {
                            AutonomousGoalDiagnostics.End(bot, GoalAttemptEnd.GroupChanged, "Camp planned for the party meetup");
                            _camp = null;
                            _nextPlanTick = 0;
                        }
                        if (AutonomousBotGroupCoordinator.PlanMeetupNearCamp(bot, planned))
                            _groupDirective = AutonomousBotGroupCoordinator.Pulse(bot);
                    }
                    return HandleGroupRendezvous(bot, _groupDirective);
                }

                eAutonomousObjectiveKind objectiveKind = AutonomousObjectiveAssignments.KindFor(bot);
                if (objectiveKind == eAutonomousObjectiveKind.GroupPve && _groupDirective?.IsDynamic != true)
                {
                    if (bot.CurrentZone?.IsDungeon == true)
                        return LeaveDungeonForGroupMatchmaking(bot);
                    // While the matchmaker assembles a full roster the bot keeps
                    // grinding an outdoor camp instead of standing idle for up to
                    // twenty minutes. It stays in the matchmaking pool (recruited
                    // between fights) and the group directive replaces this solo
                    // goal the moment a party forms.
                }

                if (objectiveKind == eAutonomousObjectiveKind.RvR)
                    return ExecuteRvr(brain, bot);

                if (_groupDirective?.IsDynamic != true && AutonomousObjectiveAssignments.IsBetweenPveTasks(bot))
                {
                    if (!AutonomousObjectiveAssignments.BetweenTaskServiceExpired(bot))
                    {
                        if (AutonomousObjectiveAssignments.WantsBetweenTaskTraining(bot) && HandlePendingTraining(bot))
                        {
                            AutonomousObjectiveAssignments.TryCompleteBetweenTaskServicesIfSatisfied(bot);
                            return true;
                        }
                        if (AutonomousObjectiveAssignments.WantsBetweenTaskInventory(bot) && TryRouteToNeededService(bot))
                            return true;
                        if (AutonomousObjectiveAssignments.WantsBetweenTaskDowntime(bot) && HandleTownIdle(brain, bot))
                            return true;
                    }
                    AutonomousObjectiveAssignments.CompleteBetweenTaskServices(bot);
                    _serviceNpc = null;
                    _serviceKind = null;
                    _trainingTrainer = null;
                    _nextPlanTick = 0;
                    return true;
                }

                if (objectiveKind == eAutonomousObjectiveKind.Battleground && _groupDirective?.IsDynamic != true)
                    return ExecuteBattleground(brain, bot);

                if (_groupDirective?.IsDynamic == true && _groupDirective.Camp != null &&
                    (!string.Equals(_camp?.Id, _groupDirective.Camp.Id, StringComparison.Ordinal) ||
                     _camp?.TargetLevel != _groupDirective.Camp.TargetLevel ||
                     _camp?.X != _groupDirective.Camp.X || _camp?.Y != _groupDirective.Camp.Y ||
                     _camp?.Z != _groupDirective.Camp.Z))
                {
                    _camp = FromSharedCamp(_groupDirective.Camp);
                    _reportedEmptySharedCampId = string.Empty;
                    BeginCampDiagnostics(bot);
                }

                // Owner 2026-11-27: a PvE party without shared progress gives its camp up even when it never
                // enters a pull hold (the 15-minute individual watchdog used to end the task first). RvR keeps
                // its own pull-hold rule; this check is GroupPve only.
                if (_groupDirective?.IsDynamic == true && _groupDirective.Leader == bot &&
                    _groupDirective.ObjectiveKind == eAutonomousObjectiveKind.GroupPve &&
                    TryGiveUpIdlePveCamp(bot, _groupDirective))
                    return true;

                if (_camp == null && GameServiceUtils.ShouldTick(_nextPlanTick))
                {
                    if (_groupDirective?.IsDynamic != true || _groupDirective.Leader == bot)
                    {
                        SelectCamp(bot);
                        if (_camp != null && _groupDirective?.IsDynamic == true)
                        {
                            AutonomousBotGroupCoordinator.PublishCamp(bot, ToSharedCamp(_camp));
                            _groupDirective = AutonomousBotGroupCoordinator.Pulse(bot);
                        }
                        else if (_camp == null && _hasCampCatalog && _groupDirective?.IsDynamic == true)
                        {
                            AutonomousBotGroupCoordinator.ReportNoAvailableCamp(bot);
                            _groupDirective = AutonomousBotGroupCoordinator.Pulse(bot);
                        }
                    }
                }

                if (_camp == null)
                {
                    if (!_hasCampCatalog)
                    {
                        // Owner 2026-11-02: a member of an RvR party keeps an RvR goal line; these XP camp texts belong
                        // to PvE plans and used to overwrite it after a route error, which made three fighters of an RvR
                        // group read as PvE camp seekers in the database.
                        if (AutonomousObjectiveAssignments.KindFor(bot) != eAutonomousObjectiveKind.RvR)
                            SetStatus(bot, "Preparing live XP camps", "Find a reachable level-appropriate XP camp",
                                "Waiting for the first complete catalog; this is not a route or group failure");
                        return true;
                    }
                    if (_groupDirective?.IsDynamic == true)
                    {
                        bot.StopMovingOnPath();
                        bot.StopMoving();
                        SetStatus(bot, "Holding group formation", _groupDirective.SharedGoal,
                            "The party is assembled while its leader chooses one shared target");
                        return true;
                    }
                    if (AutonomousObjectiveAssignments.KindFor(bot) != eAutonomousObjectiveKind.RvR)
                        SetStatus(bot, "Searching for a valid XP camp", "Find a reachable level-appropriate XP camp",
                            "No reachable non-grey camp is currently available; retrying shortly");
                    return true;
                }

                if (bot.CurrentRegionID != _camp.RegionId)
                {
                    if (_groupDirective?.IsDynamic == true && _groupDirective.Leader != bot)
                    {
                        // Owner 2026-11-25: the PvE camp road goes through the single helper; the battleground keeps
                        // its own path until point 7. The initial rendezvous is the exception: the member keeps its own
                        // route below.
                        if (_groupDirective.ObjectiveKind == eAutonomousObjectiveKind.GroupPve)
                        {
                            if (TryPveGroupTravel(bot, _camp)) return true;
                        }
                        else
                        {
                            return FollowDynamicGroupLeader(bot, _groupDirective);
                        }
                    }
                    if (_groupDirective?.ObjectiveKind == eAutonomousObjectiveKind.GroupPve)
                    {
                        if (TryPveGroupTravel(bot, _camp)) return true;
                        if (!AutonomousBotGroupCoordinator.IsCohesive(_groupDirective))
                        {
                            DbZonePoint next = FindNextCrossing(bot, _camp.RegionId, _camp.X, _camp.Y);
                            bool enteringStagingArea = next != null && _camp.IsDungeon && next.TargetRegion == _camp.RegionId &&
                                Distance(bot.X, bot.Y, next.SourceX, next.SourceY) <= AutonomousDungeonPolicy.DungeonEntranceStagingRadius;
                            bool crossingStarted = next != null && bot.Group.GetMembersInTheGroup()
                                .Any(member => member.IsAlive && member.CurrentRegionID == next.TargetRegion);
                            bool farFromCrossing = next == null || Distance(bot.X, bot.Y, next.SourceX, next.SourceY) > AutonomousGroupPace.TrailRadius;
                            if (!AutonomousGroupTravelPolicy.PveCrossingAllowsTravel(enteringStagingArea, crossingStarted))
                            {
                                if (farFromCrossing)
                                    return TravelAcrossRegions(bot);
                                bot.StopMovingOnPath();
                                bot.StopMoving();
                                SetStatus(bot, AutonomousGroupStatusText.PveHoldActivity, GoalText(),
                                    "Holding the route until the party catches up before the next region crossing");
                                return true;
                            }
                        }
                    }
                    return TravelAcrossRegions(bot);
                }

                if (_groupDirective?.IsDynamic == true &&
                    AutonomousBotGroupCoordinator.ShouldHoldDungeonArrival(bot, _groupDirective, out string dungeonHold))
                    return HandleDungeonArrivalHold(brain, bot, dungeonHold);

                var raidOrder = AutonomousRealmRaid.GetView(bot.Group);
                if (raidOrder?.Hold == true)
                {
                    if (_groupDirective?.Leader != bot) return FollowDynamicGroupLeader(bot, _groupDirective);
                    Vector3 post = new(raidOrder.Camp.X, raidOrder.Camp.Y, raidOrder.Camp.Z);
                    if (!AutonomousBotGroupCoordinator.IsCohesive(_groupDirective))
                    {
                        bot.StopMovingOnPath();
                        bot.StopMoving();
                        SetStatus(bot, "Waiting for expedition party", raidOrder.Camp.MonsterName,
                            "Keeping all eight members together on the route from the service hub");
                        return true;
                    }
                    if (TryBeginFasterStableRoute(bot, post, raidOrder.Camp.ZoneName)) return true;
                    int arrival = raidOrder.Crossing ? 32 : 175;
                    if (Vector3.DistanceSquared(new(bot.X, bot.Y, bot.Z), post) > arrival * arrival &&
                        FollowDarknessFallsRaidChain(bot, post, raidOrder.Camp.MonsterName)) return true;
                    if (Vector3.DistanceSquared(new(bot.X, bot.Y, bot.Z), post) > arrival * arrival)
                        IssuePath(bot, post, preciseArrival: raidOrder.Crossing);
                    else { bot.StopMovingOnPath(); bot.StopMoving(); }
                    SetStatus(bot, raidOrder.State, raidOrder.Camp.MonsterName,
                        "Holding the party's connected raid staging point; ordinary defense and upkeep remain active");
                    return true;
                }
                bool certifiedDarknessFallsCamp = _camp.RegionId == AutonomousDarknessFallsPolicy.RegionId &&
                    bot.CurrentRegionID == AutonomousDarknessFallsPolicy.RegionId && raidOrder == null;
                if (certifiedDarknessFallsCamp)
                {
                    // All group members, not only the leader, use the same
                    // exact-spawn 3D chain. Following the leader with one long
                    // generic path can silently end at a DF cliff or wall.
                    if (_groupDirective?.IsDynamic == true && _groupDirective.Leader == bot &&
                        !AutonomousBotGroupCoordinator.IsCohesive(_groupDirective))
                    {
                        // 2026-10-28, group albion-4272d7-005: the leader had walked 4,300 from the end of the certified route
                        // (to help a member) and waited there for its four followers, who stood at that end and cannot follow a
                        // free path in Darkness Falls: nobody moved for minutes. The leader goes back to where they are.
                        if (TryGetDarknessFallsCampRouteEnd(bot, out Vector3 routeEnd) &&
                            Vector3.DistanceSquared(new(bot.X, bot.Y, bot.Z), routeEnd) > 400 * 400 &&
                            FollowDarknessFallsCampRoute(bot))
                        {
                            if (GameLoop.GameLoopTime >= _nextDarknessFallsLeaderReturnLog)
                            {
                                _nextDarknessFallsLeaderReturnLog = GameLoop.GameLoopTime + 120_000;
                                Log.Info($"AUTONOMOUS_DF_LEADER_RETURN bot={bot.Name} group={_groupDirective.GroupId} position={bot.X},{bot.Y},{bot.Z} " +
                                         $"routeEnd={(int)routeEnd.X},{(int)routeEnd.Y},{(int)routeEnd.Z} camp=\"{_camp.Id}\"");
                            }
                            return true;
                        }
                        bot.StopMovingOnPath();
                        bot.StopMoving();
                        SetStatus(bot, AutonomousGroupStatusText.PveHoldActivity, GoalText(),
                            "Holding the certified route until every living bot is back in formation",
                            _camp.MonsterName, _camp.ZoneName);
                        return true;
                    }
                    if (FollowDarknessFallsCampRoute(bot)) return true;
                }
                if (_camp == null) return true; // the route step above may abandon the camp
                int campDistance = Distance(bot.X, bot.Y, _camp.X, _camp.Y);
                // Intercept before walking onto the spawn's camp coordinate.
                // The old arrival-first order placed melee tanks inside packs
                // before the ranged pull policy ever had a chance to run.
                if (campDistance <= 2000 && _groupDirective?.Puller == bot &&
                    AutonomousBotGroupCoordinator.UsesDefensivePullGroup(bot.Group) &&
                    AutonomousBotGroupCoordinator.CanInitiateNewPull(bot) &&
                    GameLoop.GameLoopTime >= _nextRangedPullCheckTick)
                {
                    _nextRangedPullCheckTick = GameLoop.GameLoopTime + 1500;
                    GameNPC nearbyGoal = FindCampTarget(bot);
                    if (nearbyGoal != null && AutonomousDefensivePull.TryBeginFlyingHandoff(bot, nearbyGoal))
                    {
                        SetStatus(bot, $"Ranged pulling {nearbyGoal.Name}", GoalText(),
                            "The designated puller handed an unreachable flying target to a ranged party member",
                            nearbyGoal.Name, _camp.ZoneName);
                        return true;
                    }
                    if (nearbyGoal != null &&
                        !SavageBotCombatPolicy.MustMeleePull((eCharacterClass)bot.CharacterClass.ID) &&
                        AutonomousDefensivePull.TryBegin(bot, nearbyGoal))
                    {
                        SetStatus(bot, $"Ranged pulling {nearbyGoal.Name}", GoalText(),
                            "Holding outside the spawn pack; drawing the assigned target back to the party",
                            nearbyGoal.Name, _camp.ZoneName);
                        return true;
                    }
                }
                bool physicallyAtDungeonCampPoint = certifiedDarknessFallsCamp ||
                    campDistance <= 120 && Math.Abs(bot.Z - _camp.Z) <= 100;
                bool dungeonApproach = bot.CurrentZone?.IsDungeon == true && !physicallyAtDungeonCampPoint &&
                    (campDistance > 220 || Math.Abs(bot.Z - _camp.Z) > 100 ||
                     !PathfindingProvider.Instance.HasLineOfSight(bot.CurrentZone, new(bot.X, bot.Y, bot.Z),
                         new(_camp.X, _camp.Y, _camp.Z), PathfindingProvider.Instance.DefaultFilters));
                // DF arrival is the certified attackable floor position. The
                // authored monster coordinate may be farther away or above
                // that floor; never replace the ordered chain with a generic
                // direct PathTo merely because raw spawn distance is large.
                if (!certifiedDarknessFallsCamp && (campDistance > CampArrivalRadius || dungeonApproach))
                {
                    _emptyCampSinceTick = 0;
                    _patrolDestination = null;
                    if (_groupDirective?.IsDynamic == true && _groupDirective.Leader != bot)
                    {
                        // Owner 2026-11-25: the PvE camp and battleground roads go through the single helper. The initial
                        // rendezvous is the exception: the member keeps its own route below.
                        if (_groupDirective.ObjectiveKind == eAutonomousObjectiveKind.GroupPve)
                        {
                            if (TryPveGroupTravel(bot, _camp)) return true;
                        }
                        else if (_groupDirective.ObjectiveKind == eAutonomousObjectiveKind.Battleground)
                        {
                            string field = BattlegroundBrackets.ForRegion(bot.CurrentRegionID)?.Name ?? "the battleground";
                            if (TryGroupTravel(bot, new AutonomousGroupTravelPolicy.Context(
                                    _camp?.MonsterName ?? field, _camp?.Id ?? "battleground", false, null,
                                    eAutonomousObjectiveKind.Battleground, $"Battleground: {field}")))
                                return true;
                        }
                        else
                        {
                            return FollowDynamicGroupLeader(bot, _groupDirective);
                        }
                    }
                    if (_groupDirective?.IsDynamic == true)
                    {
                        if (_groupDirective.ObjectiveKind == eAutonomousObjectiveKind.GroupPve)
                        {
                            if (TryPveGroupTravel(bot, _camp)) return true;
                        }
                        else if (_groupDirective.ObjectiveKind == eAutonomousObjectiveKind.Battleground)
                        {
                            string field = BattlegroundBrackets.ForRegion(bot.CurrentRegionID)?.Name ?? "the battleground";
                            if (TryGroupTravel(bot, new AutonomousGroupTravelPolicy.Context(
                                    _camp?.MonsterName ?? field, _camp?.Id ?? "battleground", false, null,
                                    eAutonomousObjectiveKind.Battleground, $"Battleground: {field}")))
                                return true;
                        }
                    }
                    // Each step below can abandon the camp (IssuePath rejects a route with no safe seam and
                    // clears _camp, then returns false); stop this turn instead of reading the cleared camp.
                    // Run 15: 73 NullReferenceExceptions in Tick, all right after such a route failure.
                    if (_camp == null) return true;
                    if ((_groupDirective?.IsDynamic != true || _groupDirective.Leader == bot) &&
                        TryBeginFasterStableRoute(bot, new Vector3(_camp.X, _camp.Y, _camp.Z), _camp.ZoneName))
                        return true;
                    if (_camp == null) return true;
                    // Look ahead for aggressive monsters on the way (pull, go around, or give up).
                    if (GuardOpenWorldTravel(bot, new Vector3(_camp.X, _camp.Y, _camp.Z)))
                        return true;
                    if (_camp == null) return true;
                    if (!IssuePath(bot, new Vector3(_camp.X, _camp.Y, _camp.Z)) || _camp == null)
                        return true;
                    SetStatus(bot, $"Traveling to {_camp.MonsterName}", GoalText(),
                        $"Walking through {_camp.ZoneName}; {campDistance:N0} units remain", _camp.MonsterName, _camp.ZoneName);
                    return true;
                }

                if (_groupDirective?.IsDynamic == true)
                    AutonomousBotGroupCoordinator.MarkGrinding(bot);
                return WorkCamp(brain, bot);
            }
            catch (Exception exception)
            {
                AutonomousGoalDiagnostics.End(bot, GoalAttemptEnd.Error, exception.GetType().Name);
                Log.Error($"Autonomous goal execution failed for {bot?.Name}", exception);
                _camp = null;
                _nextPlanTick = GameLoop.GameLoopTime + 15_000;
                if (bot != null)
                {
                    bot.StopMovingOnPath();
                    bot.StopMoving();
                    if (AutonomousObjectiveAssignments.KindFor(bot) != eAutonomousObjectiveKind.RvR)
                        SetStatus(bot, "Replanning after a route error", "Find a reachable level-appropriate XP camp",
                            "The previous live route failed safely; trying another camp");
                }
                return true;
            }
        }

        /// <summary>
        /// Where a bot walks to use a zone connection: the platform of a Shrouded Isles portal
        /// (it climbs onto it and crosses there), otherwise the zone point's source spot.
        /// </summary>
        private static Vector3 CrossingApproachPoint(DbZonePoint crossing) =>
            ShroudedIslesPortals.TryGetPad(crossing.Id, out Vector3 pad)
                ? pad
                : new(crossing.SourceX, crossing.SourceY, crossing.SourceZ);

        private static int CrossingApproachRadius(DbZonePoint crossing) =>
            ShroudedIslesPortals.TryGetPad(crossing.Id, out _) ? ShroudedIslesPortals.PadRadius : ZonePointArrivalRadius;

        private bool TravelAcrossRegions(GameBot bot)
        {
            CampDestination camp = _camp;
            if (camp == null)
                return true;

            // Battlegrounds have no zone connections: players arrive by teleporter and leave by the exit portal.
            if (BattlegroundBrackets.IsBattlegroundRegion(bot.CurrentRegionID) && bot.CurrentRegionID != camp.RegionId)
                return LeaveBattleground(bot);
            if (BattlegroundBrackets.IsBattlegroundRegion(camp.RegionId))
            {
                BattlegroundBrackets.Bracket bracket = BattlegroundBrackets.ForRegion(camp.RegionId);
                if (bracket == null || !BattlegroundBrackets.Allows(bracket, bot.Level))
                {
                    AbandonCamp(bot, $"{camp.ZoneName} is outside this bot's battleground level bracket");
                    return true;
                }
                return TravelToBattleground(bot, bracket, new(camp.X, camp.Y, camp.Z));
            }

            DbZonePoint crossing = FindNextCrossing(bot, camp.RegionId, camp.X, camp.Y);
            if (crossing == null)
            {
                // A capital service or trainer can stand on a walkable interior
                // component that is disconnected from both city gates in the
                // installed client mesh. If those real gates were quarantined
                // after failed physical approaches, retain the current goal and
                // recover through the same authoritative paired exit instead of
                // cycling every camp until the watchdog returns to the same city.
                if (TryRecoverBlockedCapitalEgress(bot, camp))
                    return true;
                if (TryEscapeTerminalRoutePocket(bot, new(bot.X, bot.Y, bot.Z), "NoLegalRegionRoute", new(camp.X, camp.Y, camp.Z)))
                    return true;
                AbandonCamp(bot, $"No legal region route to {camp.ZoneName}");
                return true;
            }

            if (FollowDarknessFallsHomeExit(bot, crossing)) return true;
            if (TryTownTeleportAcross(bot, crossing, camp.RegionId, camp.X, camp.Y, camp.Z)) return true;

            if (TryRepairAuditedCrossingSource(bot, crossing))
                return true;

            if (AutonomousBotGroupCoordinator.TryGetDungeonExteriorStaging(bot, _groupDirective, crossing,
                    out Vector3 exteriorSlot))
            {
                int slotDistance = Distance(bot.X, bot.Y, (int)exteriorSlot.X, (int)exteriorSlot.Y);
                if (slotDistance > AutonomousRendezvousAttendance.ArrivalRadius)
                {
                    if (!IssuePath(bot, exteriorSlot, preciseArrival: true))
                        return true;
                    SetStatus(bot, "Forming outside dungeon", GoalText(),
                        $"Taking a separate entrance formation slot; {slotDistance:N0} units remain",
                        camp.MonsterName, camp.ZoneName);
                }
                else
                {
                    bot.StopMovingOnPath();
                    bot.StopMoving();
                    SetStatus(bot, "Staged outside dungeon", GoalText(),
                        "Holding a clear formation slot until all eight members are ready to enter",
                        camp.MonsterName, camp.ZoneName);
                }
                return true;
            }

            int distance = Distance(bot.X, bot.Y, crossing.SourceX, crossing.SourceY);
            if (AtRegionCrossing(bot, crossing, distance))
            {
                bot.StopMovingOnPath();
                bot.StopMoving();
                if (!AutonomousBotGroupCoordinator.CanCrossDungeonEntrance(bot, _groupDirective, crossing,
                        out string dungeonWait))
                {
                    SetStatus(bot, "Staging outside dungeon", GoalText(), dungeonWait,
                        camp.MonsterName, camp.ZoneName);
                    return true;
                }
                if (!IsRegionPointAccessible(bot.Realm, crossing.TargetRegion, crossing.TargetX, crossing.TargetY) ||
                    !IsRegionEdgeAccessible(bot.Realm, crossing.SourceRegion, crossing.TargetRegion))
                {
                    AbandonCamp(bot, "The planned zone connection is not accessible to this realm");
                    return true;
                }

                // This is not a synthetic shortcut: crossing is an authoritative
                // DbZonePoint edge, the same paired source/target data consumed
                // by PlayerRegionChangeRequestHandler. Persistent bots have no
                // client packet/loading screen, so after physically reaching the
                // source endpoint they use that exact server-side paired exit.
                if (!AutonomousZonePointArrival.TryResolve(crossing, out Vector3 arrival) ||
                    !bot.MoveTo(crossing.TargetRegion, (int)arrival.X, (int)arrival.Y, (int)arrival.Z, crossing.TargetHeading))
                {
                    AbandonCamp(bot, "The server rejected the planned zone-border transfer");
                    return true;
                }
                AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Movement);
                _nextMoveOrderTick = GameLoop.GameLoopTime + 1200;
                SetStatus(bot, $"Crossing toward {camp.ZoneName}", GoalText(),
                    $"Used a real zone connection from region {crossing.SourceRegion} to {crossing.TargetRegion}", camp.MonsterName, camp.ZoneName);
                return true;
            }

            DbZonePoint firstRejectedCrossing = crossing;
            Vector3 rawWaypoint = CrossingApproachPoint(crossing);
            Vector3 waypoint = default;
            bool hasConnectedApproach = false;
            for (int attempt = 0; attempt < 6; attempt++)
            {
                if (TryResolveConnectedApproach(bot, rawWaypoint, CrossingApproachRadius(crossing), out waypoint))
                {
                    hasConnectedApproach = true;
                    break;
                }

                QuarantineZonePoint(bot, crossing);
                DbZonePoint alternate = FindNextCrossing(bot, camp.RegionId, camp.X, camp.Y);
                if (alternate == null || alternate.Id == crossing.Id)
                    break;
                crossing = alternate;
                rawWaypoint = CrossingApproachPoint(crossing);
            }
            if (!hasConnectedApproach)
            {
                if (TryRecoverBlockedCapitalEgress(bot, camp, firstRejectedCrossing))
                    return true;
                if (TryEscapeTerminalRoutePocket(bot, new(bot.X, bot.Y, bot.Z), "NoConnectedApproach", new(camp.X, camp.Y, camp.Z)))
                    return true;
                AbandonCamp(bot, $"No tested zone connection has a connected approach from the current surface");
                return true;
            }
            distance = Distance(bot.X, bot.Y, crossing.SourceX, crossing.SourceY);
            // The installed Lough Derg/Valley itinerary toward this Connacht
            // portal reverses at the same seam. Prefer a real ticket only when
            // its first walk and final portal activation approach both connect.
            bool connectedPortalRide = bot.Realm == eRealm.Hibernia &&
                crossing.Id == AutonomousDarknessFallsPolicy.HomeEntranceZonePointId(eRealm.Hibernia) &&
                bot.CurrentRegionID == AutonomousDarknessFallsPolicy.HomeRegion(eRealm.Hibernia) &&
                bot.CurrentZone != bot.CurrentRegion.GetZone(crossing.SourceX, crossing.SourceY);
            if (TryBeginFasterStableRoute(bot, waypoint, "the next zone connection",
                    connectedPortalRide ? rawWaypoint : null))
                return true;
            if (_connectedPortalRideSearchFoundNoChoice &&
                AutonomousDarknessFallsPolicy.IsAuditedHiberniaExteriorLoop(
                    bot.Realm, crossing, bot.CurrentRegionID, bot.CurrentZone?.ID ?? 0,
                    new Vector3(bot.X, bot.Y, bot.Z), bot.Group?.MemberCount ?? 1))
            {
                AbandonCamp(bot, "No connected real ticket past the audited Hibernia DF exterior seam");
                return true;
            }
            if (GuardOpenWorldTravel(bot, waypoint))
                return true;
            if (!IssuePath(bot, waypoint, preciseArrival: true))
                return true;
            SetStatus(bot, $"Traveling to {camp.MonsterName}", GoalText(),
                $"Walking to the next zone connection; {distance:N0} units remain", camp.MonsterName, camp.ZoneName);
            return true;
        }

        private bool TryRouteToNeededService(GameBot bot)
        {
            eWorldServiceKind? needed = AutonomousBotEconomy.GetNeededService(bot);
            if (needed is not eWorldServiceKind.RealmExchange and not eWorldServiceKind.Vendor and not eWorldServiceKind.DyeMerchant and not eWorldServiceKind.SealMerchant)
            {
                _serviceNpc = null;
                _serviceKind = null;
                return false;
            }

            if (needed == eWorldServiceKind.DyeMerchant && _serviceNpc is GameMerchant served &&
                AutonomousBotDyeing.HasPassed(bot, served))
            {
                // Already tried here: the bot used to stay at this merchant, the chosen NPC being kept while the need stays the same.
                _serviceNpc = null;
                _serviceKind = null;
                _nextServiceSearchTick = 0;
            }

            if (_serviceNpc?.ObjectState is not GameObject.eObjectState.Active || _serviceKind != needed)
            {
                // A failed search is repeated at most every ten seconds for the
                // same need; the bot keeps reporting that it is waiting.
                if (_serviceKind != needed || GameServiceUtils.ShouldTick(_nextServiceSearchTick))
                {
                    _serviceNpc = FindReachableService(bot, needed.Value);
                    _serviceKind = needed;
                    _nextServiceSearchTick = _serviceNpc == null ? GameLoop.GameLoopTime + 10_000 : 0;
                }
                else
                {
                    _serviceNpc = null;
                }
            }
            if (_serviceNpc == null && needed == eWorldServiceKind.DyeMerchant)
            {
                // Tinting is a nicety: no reachable dye merchant means no trip for two hours, never a bot held in place.
                AutonomousBotDyeing.FinishTrip(bot, "no reachable merchant", AutonomousBotDyeing.RetryDelay);
                AutonomousBotEconomy.MarkEconomyChanged(bot.DatabaseID);
                _serviceKind = null;
                return false;
            }
            if (_serviceNpc == null && needed == eWorldServiceKind.SealMerchant)
            {
                // Seal gear is optional: with no reachable seal merchant the bot simply carries on.
                _serviceKind = null;
                return false;
            }
            if (_serviceNpc == null)
            {
                SetStatus(bot, "Waiting for a real world service", "Clear backpack or visit the Realm Exchange",
                    needed == eWorldServiceKind.RealmExchange
                        ? "No reachable Realm Exchange broker in this realm capital is currently loaded"
                        : "No reachable ordinary merchant is currently loaded");
                return true;
            }

            CampDestination destination = new($"service-{needed}-{_serviceNpc.ObjectID}", _serviceNpc.Name,
                _serviceNpc.CurrentZone?.Description ?? _serviceNpc.CurrentRegion?.Description ?? "service", _serviceNpc.CurrentRegionID,
                _serviceNpc.X, _serviceNpc.Y, _serviceNpc.Z, 1, false, false);
            if (bot.CurrentRegionID != destination.RegionId)
            {
                CampDestination previous = _camp;
                _camp = destination;
                bool moving = TravelAcrossRegions(bot);
                _camp = previous;
                return moving;
            }

            int distance = Distance(bot.X, bot.Y, destination.X, destination.Y);
            int interactionRadius = Math.Max(32, GS.ServerProperties.Properties.WORLD_PICKUP_DISTANCE);
            if (!bot.IsWithinRadius(_serviceNpc, interactionRadius))
            {
                Vector3 rawPoint = new(destination.X, destination.Y, destination.Z);
                Vector3 point = rawPoint;
                Zone serviceZone = _serviceNpc.CurrentZone;
                bool clearSight = needed == eWorldServiceKind.RealmExchange;
                bool hasCachedApproach = !_routeInterruptedByCombat &&
                    _verifiedApproachPoint.HasValue && _verifiedApproachTarget.HasValue &&
                    _verifiedApproachZone == serviceZone &&
                    _verifiedApproachRadius == interactionRadius &&
                    Vector3.DistanceSquared(_verifiedApproachTarget.Value, rawPoint) <= 16 * 16;
                if (hasCachedApproach)
                {
                    point = _verifiedApproachPoint.Value;
                }
                else if (TryRecallServiceApproach(bot, _serviceNpc, rawPoint, serviceZone, interactionRadius, clearSight,
                             AutonomousServiceApproachStore.Method.JordheimHotspot, out point))
                {
                }
                else if (AutonomousRouteHotspotRepair.TryResolveJordheimServiceApproach(
                        PathfindingProvider.Instance, serviceZone, bot.CurrentRegionID,
                        new(bot.X, bot.Y, bot.Z), rawPoint, interactionRadius, out point))
                {
                    SetVerifiedApproach(rawPoint, point, serviceZone, interactionRadius);
                    RememberServiceApproach(_serviceNpc, serviceZone, interactionRadius, clearSight,
                        AutonomousServiceApproachStore.Method.JordheimHotspot, point);
                }
                else
                {
                    int arrivalRadius = Math.Max(16, interactionRadius - 16);
                    // Use the same connected interaction-point resolver already
                    // used by trainers and real zone gates. Falling back to the
                    // authored point preserves legacy behavior without a mesh.
                    // The Realm Exchange prefers a point with a clear view of the
                    // broker so bots never trade through a pillar or hallway wall.
                    if (TryRecallServiceApproach(bot, _serviceNpc, rawPoint, serviceZone, arrivalRadius, clearSight,
                            AutonomousServiceApproachStore.Method.Normal, out point))
                    {
                    }
                    else
                    {
                        bool resolved = TryResolveConnectedApproach(bot, rawPoint, arrivalRadius, out point,
                            clearSight
                                ? AutonomousZonePointApproach.ClearSightOf(PathfindingProvider.Instance, serviceZone, rawPoint)
                                : null,
                            candidate => AutonomousZonePointApproach.WithinInteractionReach(candidate, rawPoint, interactionRadius));
                        if (resolved)
                        {
                            if (serviceZone != null && VerifiedApproachMatches(rawPoint, serviceZone, arrivalRadius))
                                RememberServiceApproach(_serviceNpc, serviceZone, arrivalRadius, clearSight,
                                    AutonomousServiceApproachStore.Method.Normal, _verifiedApproachPoint.Value);
                        }
                        else if (_serviceApproachFailures.Observe(AutonomousServiceReachability.Key(_serviceNpc),
                                     Vector3.Distance(new(bot.X, bot.Y, bot.Z), rawPoint), GameLoop.GameLoopTime))
                        {
                            // No way to stand beside this service and no progress toward it for a minute (Grimspound's
                            // Kel and Kuz, 2026-10-17): skip it and choose another instead of searching every turn.
                            // Earlier failures walk toward the authored point as before.
                            // Owner 2026-11-09: a bot near it is first placed beside it, when a spot joins the service and the bot.
                            if (TrySnapBesideService(bot, _serviceNpc, rawPoint, Math.Max(16, interactionRadius)))
                            {
                                _serviceApproachFailures.Reset();
                                return true;
                            }
                            _serviceApproachFailures.Reset();
                            string service = AutonomousServiceReachability.Key(_serviceNpc);
                            bool shared = AutonomousServiceReachability.ReportFailure(_serviceNpc, bot.DatabaseID, GameLoop.GameLoopTime);
                            Log.Info($"AUTONOMOUS_SERVICE_UNREACHABLE bot={bot.Name} id={bot.DatabaseID} service=\"{_serviceNpc.Name}\" " +
                                     $"region={_serviceNpc.CurrentRegionID} at={_serviceNpc.X},{_serviceNpc.Y},{_serviceNpc.Z} " +
                                     $"from={bot.X},{bot.Y},{bot.Z} skippedByAll={shared}");
                            _serviceNpc = null;
                            _nextServiceSearchTick = 0;
                            bot.StopMovingOnPath();
                            bot.StopMoving();
                            SetStatus(bot, "Choosing another merchant", ServiceGoalText(needed.Value),
                                "The chosen service has no reachable spot to stand beside it", string.Empty, destination.ZoneName);
                            return true;
                        }
                    }
                }
                if (TryBeginFasterStableRoute(bot, point, _serviceNpc.Name))
                    return true;
                IssuePath(bot, point, preciseArrival: true);
                SetStatus(bot, $"Traveling to {_serviceNpc.Name}", ServiceGoalText(needed.Value),
                    "Routing to a real world service before resuming progression", _serviceNpc.Name, destination.ZoneName);
                return true;
            }

            if (_serviceNpc is GameMerchant supplyMerchant &&
                FrontierSupplyMerchantPolicy.Label(supplyMerchant.TradeItems?.ItemsListID) != null &&
                !ApproachSupplyMerchant(bot, supplyMerchant))
            {
                SetStatus(bot, $"Approaching {_serviceNpc.Name}", "Use a nearby merchant interaction spot",
                    "Leaving room around the supply merchant", _serviceNpc.Name, destination.ZoneName);
                return true;
            }
            bot.StopMovingOnPath();
            bot.StopMoving();
            SetStatus(bot, $"Ready to use {_serviceNpc.Name}", ServiceGoalText(needed.Value),
                "Reached the real service; BotBrain will transact only within range", _serviceNpc.Name, destination.ZoneName);
            bot.StopFollowing();
            // Hand the exact reached broker to the transaction layer after
            // stopping the route. Do not rely on a separate nearby-NPC lookup
            // on an earlier AI turn to rediscover the service destination.
            if (bot.Brain is BotBrain serviceBrain)
            {
                // An old attack stance is not combat. The transaction guard
                // correctly refuses attacking actors, but routing never cleared
                // that stance after arrival. Never interrupt real aggro/casts.
                if (!bot.InCombat && !serviceBrain.HasAggro && !bot.IsCasting)
                    bot.StopAttack();
                serviceBrain.TryUseArrivedAutonomousService(_serviceNpc);
            }
            if (needed == eWorldServiceKind.DyeMerchant && _serviceNpc is GameMerchant dyeMerchant)
            {
                long standNow = GameLoop.GameLoopTime;
                long standLast = _dyeStandLastTick;
                _dyeStandLastTick = standNow;
                if (_dyeStandSinceTick == 0 || standNow - standLast > 10_000) _dyeStandSinceTick = standNow;
                else if (standNow - _dyeStandSinceTick >= DyeStandGiveUpMilliseconds)
                {
                    _dyeStandSinceTick = 0;
                    AutonomousBotDyeing.GiveUpAtMerchant(bot, dyeMerchant,
                        $"stood a minute beside the merchant without a transaction (wantsInventory={AutonomousObjectiveAssignments.WantsBetweenTaskInventory(bot)} " +
                        $"expired={AutonomousObjectiveAssignments.BetweenTaskServiceExpired(bot)} grouped={bot.Group != null} combat={bot.InCombat} " +
                        $"attacking={bot.IsAttacking} casting={bot.IsCasting} moving={bot.IsMoving} " +
                        $"merchantWaitMs={(bot.Brain as BotBrain)?.MerchantServiceWaitMilliseconds}) " +
                        AutonomousBotDyeing.DescribeGates(bot, dyeMerchant));
                    _serviceNpc = null;
                    _serviceKind = null;
                    _nextServiceSearchTick = 0;
                }
            }
            else
                _dyeStandSinceTick = 0;
            return true;
        }

        private static string ServiceGoalText(eWorldServiceKind kind) => kind switch
        {
            eWorldServiceKind.RealmExchange => "Use the Realm Exchange",
            eWorldServiceKind.DyeMerchant => "Tint the worn armor at the capital dye merchants",
            eWorldServiceKind.SealMerchant => "Trade Darkness Falls seals for seal gear",
            _ => "Sell ordinary backpack loot"
        };

        private static GameNPC FindReachableService(GameBot bot, eWorldServiceKind kind)
        {
            if (kind == eWorldServiceKind.DyeMerchant)
            {
                GameMerchant dyer = AutonomousBotDyeing.FindTripMerchant(bot);
                return dyer != null && IsServiceCandidate(bot, dyer) &&
                       !AutonomousServiceReachability.IsSkipped(dyer, bot.DatabaseID, GameLoop.GameLoopTime)
                    ? dyer : null;
            }

            HashSet<ushort> reachable = ReachableRegions(bot.Realm, bot.CurrentRegionID);
            bool exchange = kind == eWorldServiceKind.RealmExchange;
            GameNPC best = null;
            double bestMinutes = double.MaxValue;
            int bestRank = int.MaxValue;
            if (kind == eWorldServiceKind.SealMerchant)
            {
                // Only the bot's own realm's seal merchants in Darkness Falls that have something it can pay for.
                foreach (GameMerchant merchant in bot.CurrentRegion?.Merchants ?? [])
                    if (merchant is GameDarknessFallsSealsMerchant seals && IsServiceCandidate(bot, seals) &&
                        AutonomousBotEconomy.FindSealPurchase(bot, seals) != null)
                        ConsiderService(seals);
                return best;
            }
            // Same candidates and ordering as before (first candidate wins a tie,
            // like OrderBy + FirstOrDefault), but merchants come from each
            // region's live merchant index instead of scanning every monster,
            // pet and bot object. Brokers only ever qualify in capital cities.
            foreach (Region region in WorldMgr.GetAllRegions())
            {
                if (region == null || region.IsHousing ||
                    !AutonomousCapnBryGoalCatalog.IsClassicOrShroudedIslesExpansion(region.Expansion) ||
                    !reachable.Contains(region.ID))
                    continue;

                if (exchange)
                {
                    if (!region.IsCapitalCity)
                        continue;
                    foreach (GameNPC npc in region.Objects.OfType<GameNPC>())
                    {
                        if (npc is RealmExchangeBroker broker && IsServiceCandidate(bot, broker) &&
                            broker.CurrentRegion?.IsCapitalCity == true && (broker.Realm == eRealm.None || broker.Realm == bot.Realm))
                            ConsiderService(broker);
                    }
                }
                else
                {
                    foreach (GameMerchant merchant in region.Merchants)
                    {
                        if (IsServiceCandidate(bot, merchant) && (merchant.Realm == eRealm.None || merchant.Realm == bot.Realm))
                            ConsiderService(merchant);
                    }
                }
            }
            return best;

            void ConsiderService(GameNPC npc)
            {
                if (AutonomousServiceReachability.IsSkipped(npc, bot.DatabaseID, GameLoop.GameLoopTime))
                    return;
                double minutes = EstimateTravelMinutes(bot, npc.CurrentRegionID, npc.X, npc.Y);
                // Owner 2026-11-07: a level-50 bot sells its loot at a merchant of its realm capital first (the brokers and the
                // dye merchants are there already); the nearest by travel time decides among the equals.
                int rank = CapitalFirstRank(bot.Level, npc.CurrentRegion?.IsCapitalCity == true);
                if (rank < bestRank || rank == bestRank && minutes < bestMinutes)
                {
                    bestRank = rank;
                    bestMinutes = minutes;
                    best = npc;
                }
            }
        }

        private static bool IsServiceCandidate(GameBot bot, GameNPC npc) =>
            npc.ObjectState is GameObject.eObjectState.Active && npc.CurrentZone != null && IsZoneAccessible(bot.Realm, npc.CurrentZone);

        private bool HandlePendingTraining(GameBot bot)
        {
            if (!AutonomousObjectiveAssignments.WantsBetweenTaskTraining(bot) || !bot.HasSpendableAutonomousTrainingPoints)
            {
                _trainingTrainer = null;
                return false;
            }

            if (_trainingTrainer?.ObjectState is not GameObject.eObjectState.Active)
                _trainingTrainer = null;

            if (_trainingTrainer == null)
            {
                if (!GameServiceUtils.ShouldTick(_nextTrainingDecisionTick))
                    return false;

                _nextTrainingDecisionTick = GameLoop.GameLoopTime + 60_000 + bot.ObjectID % 20_000;
                // The once-per-task boundary roll already chose this trainer visit.
                _trainingTrainer = FindReachableClassTrainer(bot);
                if (_trainingTrainer == null)
                    return false;

                // Training is a committed live-world goal, not a field action.
                AutonomousGoalDiagnostics.End(bot, GoalAttemptEnd.ServiceDetour, "Visiting a trainer");
                _camp = null;
                _campStartedTick = 0;
                _patrolDestination = null;
                _pendingStableChoice = null;
                if (bot.PersistentRecord != null)
                    bot.PersistentRecord.CurrentCampId = string.Empty;
            }

            GameTrainer trainer = _trainingTrainer;
            if (bot.CurrentRegionID != trainer.CurrentRegionID)
                return TravelToTrainerRegion(bot, trainer);

            int distance = Distance(bot.X, bot.Y, trainer.X, trainer.Y);
            if (distance > 300)
            {
                Vector3 rawDestination = new(trainer.X, trainer.Y, trainer.Z);
                if (!TryResolveTrainerApproach(bot, trainer, out Vector3 destination))
                {
                    RejectTrainerAnchor(bot, trainer, "The trainer has no connected interaction approach from this surface");
                    return true;
                }
                if (TryBeginFasterStableRoute(bot, destination, trainer.Name))
                    return true;
                IssuePath(bot, destination, preciseArrival: true);
                SetStatus(bot, $"Traveling to {trainer.Name}", "Train newly earned specialization points",
                    $"Walking to the real class trainer; {distance:N0} units remain", trainer.Name,
                    trainer.CurrentZone?.Description ?? trainer.CurrentRegion?.Description ?? string.Empty);
                return true;
            }

            bot.StopMovingOnPath();
            bot.StopMoving();
            if (bot.TrainPendingSpecializations(trainer))
            {
                SetStatus(bot, $"Training with {trainer.Name}", "Train newly earned specialization points",
                    $"Spent earned points through level {bot.Level} in the locked {bot.BotSpec?.SpecType} plan",
                    trainer.Name, trainer.CurrentZone?.Description ?? string.Empty, true);
                _trainingTrainer = null;
                _nextPlanTick = GameLoop.GameLoopTime + 2_500;
                return true;
            }

            _trainingTrainer = null;
            _nextTrainingDecisionTick = GameLoop.GameLoopTime + 60_000;
            return false;
        }

        private bool TravelToTrainerRegion(GameBot bot, GameTrainer trainer)
        {
            DbZonePoint crossing = FindNextCrossing(bot, trainer.CurrentRegionID, trainer.X, trainer.Y);
            if (crossing == null)
            {
                _trainingTrainer = null;
                _nextTrainingDecisionTick = GameLoop.GameLoopTime + 120_000;
                SetStatus(bot, "Postponing class training", "Resume ordinary progression",
                    "No legal route to the selected trainer was available; training will be retried later");
                return false;
            }

            if (FollowDarknessFallsHomeExit(bot, crossing)) return true;
            if (TryTownTeleportAcross(bot, crossing, trainer.CurrentRegionID, trainer.X, trainer.Y, trainer.Z)) return true;

            if (TryRepairAuditedCrossingSource(bot, crossing))
                return true;

            int distance = Distance(bot.X, bot.Y, crossing.SourceX, crossing.SourceY);
            if (AtRegionCrossing(bot, crossing, distance))
            {
                bot.StopMovingOnPath();
                bot.StopMoving();
                if (!IsRegionPointAccessible(bot.Realm, crossing.TargetRegion, crossing.TargetX, crossing.TargetY) ||
                    !AutonomousZonePointArrival.TryResolve(crossing, out Vector3 arrival) ||
                    !bot.MoveTo(crossing.TargetRegion, (int)arrival.X, (int)arrival.Y, (int)arrival.Z, crossing.TargetHeading))
                {
                    _trainingTrainer = null;
                    _nextTrainingDecisionTick = GameLoop.GameLoopTime + 120_000;
                    return false;
                }
                AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Movement);
                return true;
            }

            Vector3 rawWaypoint = CrossingApproachPoint(crossing);
            if (!TryResolveConnectedApproach(bot, rawWaypoint, CrossingApproachRadius(crossing), out Vector3 waypoint))
            {
                RejectTrainerAnchor(bot, trainer,
                    $"Zone connection {crossing.Id} has no connected approach from the current surface");
                return true;
            }
            if (TryBeginFasterStableRoute(bot, waypoint, "the next trainer route connection"))
                return true;
            IssuePath(bot, waypoint, preciseArrival: true);
            SetStatus(bot, $"Traveling to {trainer.Name}", "Train newly earned specialization points",
                $"Walking to the next zone connection; {distance:N0} units remain", trainer.Name,
                trainer.CurrentZone?.Description ?? string.Empty);
            return true;
        }

        /// <summary>A level-50 bot belongs to the frontier: its trainer visit and its town break are in the realm capital.</summary>
        public static bool PrefersCapitalServices(int level) => level >= 50;

        /// <summary>Sort key for a service place: 0 for the capital of a bot that prefers it, 1 for every other place.</summary>
        public static int CapitalFirstRank(int level, bool inCapital) => PrefersCapitalServices(level) && inCapital ? 0 : 1;

        /// <summary>
        /// Owner 2026-11-12: a level-50 bot trains first at a Master Trainer in its own region (the one at its realm's border keep, where
        /// the bots enter the frontier), then in the capital, then anywhere. Sort key: 0, 1 or 2. Pure.
        /// </summary>
        public static int TrainerRank(bool prefersCapital, bool masterTrainer, bool sameRegion, bool inCapital) =>
            prefersCapital && masterTrainer && sameRegion ? 0 : prefersCapital && inCapital ? 1 : 2;

        private GameTrainer FindReachableClassTrainer(GameBot bot)
        {
            foreach (GameTrainer expired in _failedTrainerAnchors
                         .Where(pair => pair.Value <= GameLoop.GameLoopTime).Select(pair => pair.Key).ToArray())
                _failedTrainerAnchors.Remove(expired);
            HashSet<ushort> reachable = ReachableRegions(bot.Realm, bot.CurrentRegionID);
            eCharacterClass characterClass = (eCharacterClass)bot.CharacterClass.ID;
            // Owner 2026-11-07: after a restart 48 RvR bots left their border keep for a trainer in the Shrouded Isles (the nearest
            // by travel time) and lost minutes coming back (POCKET_ESCAPE, CAPITAL_EGRESS_RECOVERY). A level-50 bot trains in its
            // realm's capital, where the Master Trainer teaches every class; the other trainers stay as the fallback. The test is
            // the level, not the objective: at a task boundary an RvR bot is still carrying its last PvE assignment.
            ushort capitalRegion = PrefersCapitalServices(bot.Level) ? AutonomousStuckWatchdog.SafeCapitalFor(bot.Realm).RegionId : (ushort)0;
            GameTrainer[] candidates = WorldMgr.GetAllRegions()
                .Where(region => region != null &&
                                 AutonomousCapnBryGoalCatalog.IsClassicOrShroudedIslesExpansion(region.Expansion) &&
                                 reachable.Contains(region.ID))
                .SelectMany(region => region.Objects.OfType<GameTrainer>())
                .Where(trainer => trainer.ObjectState is GameObject.eObjectState.Active &&
                                  (trainer.Realm is eRealm.None || trainer.Realm == bot.Realm))
                .Where(trainer => !_failedTrainerAnchors.ContainsKey(trainer))
                .Where(trainer => trainer.TrainedClass == characterClass || trainer.TrainedClass == eCharacterClass.Unknown)
                .Where(trainer => trainer.CurrentZone == null || IsZoneAccessible(bot.Realm, trainer.CurrentZone))
                .OrderBy(trainer => TrainerRank(PrefersCapitalServices(bot.Level), trainer.TrainedClass == eCharacterClass.Unknown,
                    trainer.CurrentRegionID == bot.CurrentRegionID, capitalRegion != 0 && trainer.CurrentRegionID == capitalRegion))
                .ThenBy(trainer => trainer.TrainedClass == characterClass ? 0 : 1)
                .ThenBy(trainer => EstimateTravelMinutes(bot, trainer.CurrentRegionID, trainer.X, trainer.Y))
                .ToArray();
            foreach (GameTrainer trainer in candidates)
            {
                if (trainer.CurrentRegionID != bot.CurrentRegionID ||
                    TryResolveTrainerApproach(bot, trainer, out _))
                    return trainer;
                _failedTrainerAnchors[trainer] = GameLoop.GameLoopTime + 30 * 60_000;
            }
            return null;
        }

        private bool LeaveDungeonForGroupMatchmaking(GameBot bot)
        {
            AutonomousStuckWatchdog.CapitalLocation capital = AutonomousStuckWatchdog.SafeCapitalFor(bot.Realm);
            if (capital.RegionId == 0)
                return true;
            CampDestination previous = _camp;
            _camp = new("group-matchmaking-egress", "group rendezvous", capital.Name,
                capital.RegionId, capital.X, capital.Y, capital.Z, 1, false, false);
            bool handled = TravelAcrossRegions(bot);
            _camp = previous;
            if (bot.CurrentZone?.IsDungeon == true)
                SetStatus(bot, "Leaving dungeon for group meetup", "Join a same-realm group-PvE party",
                    "Using the real dungeon exit before waiting for matchmaking; no watchdog relocation is needed");
            return handled;
        }

        private bool HandleGroupRendezvous(GameBot bot, AutonomousBotGroupCoordinator.Directive directive)
        {
            GameBot leader = directive.Leader;
            // Owner 2026-11-02: "i membri del gruppo devono comportarsi come companion del bot leader". A member of a
            // frontier party holds the same continuous formation order a companion holds on its player, so there is
            // no staging point to wait for and nothing to park for: the leader is the formation, and the only pause
            // left is the leader's own (600 to stop, 300 to move on). Sieges never reach this handler.
            if (directive.ObjectiveKind == eAutonomousObjectiveKind.RvR && leader != null && bot != leader)
                return FollowDynamicGroupLeader(bot, directive);
            if (TrySupportFightingMember(bot, directive)) return true;
            bool leaderStaging = directive.Phase == "Leader staging";
            if ((leaderStaging || directive.Phase == "Regrouping" && !directive.LeaderReadyForAssembly) && bot != leader)
            {
                // Owner 2026-11-02: an RvR member leaves this branch before it (it holds its leader like a companion), so
                // this parking belongs to the PvE meetup; the frontier support rule lives in ExecuteRvr.
                bot.WakeRecoveryRest();
                bot.StopMovingOnPath();
                bot.StopMoving();
                SetStatus(bot, leaderStaging ? "Waiting for group leader" : "Waiting for regroup leader",
                    directive.SharedGoal,
                    $"Leader {leader?.Name ?? "unknown"} is establishing the formation point in {directive.RendezvousName}");
                return true;
            }
            if (AutonomousBotGroupCoordinator.IsRendezvousRouteHeld(bot, directive.GroupId))
            {
                bot.WakeRecoveryRest();
                bot.StopMovingOnPath();
                bot.StopMoving();
                bool raidMuster = AutonomousRealmRaid.GetView(bot.Group)?.Muster == true;
                SetStatus(bot, raidMuster ? "Expedition hub route failed" : "Waiting for group no-show timeout", directive.SharedGoal,
                    raidMuster ? "The failed hub approach was logged; the expedition's staging deadline remains authoritative" :
                    "The assigned route was proven unreachable; holding safely until the existing 15-minute meetup deadline");
                return true;
            }
            if (bot.CurrentRegionID != directive.RendezvousRegion)
            {
                bot.WakeRecoveryRest();
                return TravelToGroupRegion(bot, directive, directive.RendezvousRegion,
                    (int)directive.Rendezvous.X, (int)directive.Rendezvous.Y,
                    leaderStaging ? directive.RendezvousName : "group rendezvous");
            }

            Vector3 formation = AutonomousBotGroupCoordinator.RendezvousFormationPoint(bot, directive.GroupId,
                directive.Rendezvous,
                bot.CurrentRegion?.IsDungeon == true || bot.CurrentZone?.IsDungeon == true);
            Vector3 position = new(bot.X, bot.Y, bot.Z);
            int distance = (int)Math.Ceiling(Vector3.Distance(position, formation));
            bool tight = bot.CurrentRegion?.IsDungeon == true || bot.CurrentZone?.IsDungeon == true;
            // Reserve movement completion margin inside the attendance circle.
            int arrivalRadius = AutonomousRendezvousAttendance.ApproachRadius(tight);
            if (!AutonomousRendezvousAttendance.IsAtSlot(position, formation, tight))
            {
                bot.WakeRecoveryRest();
                if (TryBeginFasterStableRoute(bot, directive.Rendezvous, "the group rendezvous"))
                    return true;

                // Group formation used to send the raw slot straight to the
                // mover.  The formation was validated when the party formed,
                // but a member can change zones, be released, or move between
                // pulses before its first route order.  In that case Detour
                // correctly rejects the stale start/slot pair, while the
                // controller kept reporting a live travel status and retried
                // forever.  Resolve the *current* actor-to-slot corridor here
                // and reselect the rendezvous if the mesh has genuinely lost
                // connectivity; no teleport is used as a route fix.
                bot.StopFollowing();
                // Resolve well inside the slot's attendance boundary. The
                // mover's own completion tolerance must fit inside it too.
                if (!TryResolveConnectedApproach(bot, formation, arrivalRadius, out Vector3 approach))
                {
                    AutonomousBotGroupCoordinator.ReportUnreachableRendezvous(
                        bot, directive.GroupId,
                        "The current member-to-formation navmesh corridor is disconnected");
                    SetStatus(bot, "Replanning group rendezvous", directive.SharedGoal,
                        "The selected formation slot is not connected from this member's current surface");
                    return true;
                }

                if (!IssuePath(bot, approach, preciseArrival: true))
                {
                    AutonomousBotGroupCoordinator.ReportUnreachableRendezvous(
                        bot, directive.GroupId,
                        "The current member-to-formation path order was rejected by the navmesh");
                    SetStatus(bot, "Replanning group rendezvous", directive.SharedGoal,
                        "The selected formation route was rejected; choosing a connected rendezvous");
                    return true;
                }
                SetStatus(bot, leaderStaging ? $"Leader traveling to {directive.RendezvousName}" : "Meeting up with group",
                    directive.SharedGoal,
                    $"Traveling to the safe formation point; {distance:N0} units remain", string.Empty,
                    directive.RendezvousName);
                return true;
            }

            bot.StopMovingOnPath();
            bot.StopMoving();
            SetStatus(bot, leaderStaging ? $"Leader ready in {directive.RendezvousName}" : "Formed up at rendezvous",
                directive.SharedGoal, leaderStaging
                    ? "The leader arrived; inviting the remaining members to form around this position"
                    : $"Waiting in formation for {directive.BotMemberCount:N0} bot members");
            return true;
        }

        private bool HandleGroupCombatAndRecovery(BotBrain brain, GameBot bot,
            AutonomousBotGroupCoordinator.Directive directive)
        {
            if (directive.GroupCombatActive)
            {
                // A member fighting beyond assist range used to leave everyone else
                // standing here until its fight ended; walk over and help instead.
                // RvR combat never reaches this method (it is distributed member by member); the support rule for a
                // frontier party lives in ExecuteRvr. This stays the PvE pull-recovery path it always was.
                // Owner 2026-11-21: also toward a comrade whose target is beyond the assist range (AutonomousGroupCombat.NeedsHelpWalkPve).
                GameBot fightingMember = !brain.HasAggro && !bot.IsAttacking
                    ? AutonomousGroupCombat.MemberToWalkToPve(bot, GameLoop.GameLoopTime)
                    : null;
                if (fightingMember == null)
                {
                    bot.StopMovingOnPath();
                    bot.StopMoving();
                }
                bot.WakeRecoveryRest();
                if (brain.TryAssistAutonomousPveCombat())
                    return false;
                if (brain.CheckHeals()) return true;
                if (fightingMember != null)
                {
                    IssuePath(bot, new(fightingMember.X, fightingMember.Y, fightingMember.Z), retargetWhileMoving: true);
                    SetStatus(bot, $"Moving to help {fightingMember.Name}", directive.SharedGoal,
                        $"{fightingMember.Name} is fighting beyond assist range; the party goes to help");
                    return true;
                }
                SetStatus(bot, "Defending traveling group", directive.SharedGoal,
                    "The formation route is paused until the threat attacking the party is cleared");
                return true;
            }

            bot.StopMovingOnPath();
            bot.StopMoving();
            if (brain.CheckHeals()) return true;
            bool full = AutonomousRestPolicy.IsFullyRecovered(bot.HealthPercent, bot.ManaPercent,
                bot.EndurancePercent, bot.MaxMana > 0);
            if (full)
                bot.WakeRecoveryRest();
            else if (!BotRestRecovery.BlocksRest(bot))
                bot.BeginRecoveryRest();
            SetStatus(bot, "Recovering before travel", directive.SharedGoal,
                $"Route paused until every member is full: HP {bot.HealthPercent}% • power {bot.ManaPercent}% • endurance {bot.EndurancePercent}%");
            return true;
        }

        /// <summary>
        /// Owner 2026-11-11: a frontier party's leader that is gathering the party (the hold before a pull, the rendezvous, the regroup)
        /// while a member is still in a fight walks to the member in a fight nearest to it and helps; the party, which follows its
        /// leader like companions do, goes with it. A member whose fight has gone two minutes without a real blow no longer counts
        /// (AutonomousGroupCombat.HelpEngagementMilliseconds).
        /// </summary>
        private bool TrySupportFightingMember(GameBot bot, AutonomousBotGroupCoordinator.Directive directive)
        {
            if (directive?.IsDynamic != true || directive.ObjectiveKind != eAutonomousObjectiveKind.RvR ||
                directive.Leader != bot || !bot.IsAlive || bot.IsOnStableMasterRoute ||
                bot.InCombat || bot.IsAttacking || (bot.Brain as BotBrain)?.HasAggro == true)
                return false;
            GameBot fighter = AutonomousGroupCombat.NearestNeedingHelp(bot, GameLoop.GameLoopTime);
            if (fighter == null || bot.GetDistanceTo(fighter) <= AutonomousGroupPace.CohesionRadius)
                return false;
            IssuePath(bot, new Vector3(fighter.X, fighter.Y, fighter.Z), retargetWhileMoving: true);
            SetStatus(bot, $"Supporting {fighter.Name} in combat", directive.SharedGoal,
                $"{fighter.Name} is still fighting; the leader goes to support it before the party moves on");
            return true;
        }

        private bool HandleRecoveryRegroup(BotBrain brain, GameBot bot)
        {
            if (!_regroupRouteCleared)
            {
                _regroupRouteCleared = true;
                AutonomousGoalDiagnostics.End(bot, GoalAttemptEnd.GroupChanged, "Party casualty; regroup before new pulls");
                ReleaseOwnedSiegeRams(bot);
                AutonomousPetSupport.ReleaseFieldTurrets(bot);
                _camp = null;
                _rvrDestination = null;
                _rvrApproachDestination = null;
                _patrolDestination = null;
                _pendingStableChoice = null;
                _issuedRouteDestination = null;
                _routeRecoveryWaypoint = null;
                _nextPlanTick = 0;
                bot.StopMovingOnPath();
                bot.StopMoving();
                bot.TargetObject = null;
                if (bot.PersistentRecord != null) bot.PersistentRecord.CurrentCampId = string.Empty;
            }
            if (TrySupportFightingMember(bot, _groupDirective)) return true;
            // Owner 2026-11-02: an RvR member holds its leader like a companion. This method belongs to the PvE
            // meetup and used to overwrite the follow order with "Formed up at rendezvous" and a rest, so a frontier
            // member stopped following the leader that was still walking.
            if (_groupDirective != null && _groupDirective.ObjectiveKind == eAutonomousObjectiveKind.RvR &&
                _groupDirective.Leader != null && _groupDirective.Leader != bot)
                return FollowDynamicGroupLeader(bot, _groupDirective);
            // Normal resurrection/healing and reactive combat remain enabled.
            // No teleport, resource refill, or forced stable dismount occurs.
            if (brain.CheckHeals()) return true;
            // 2026-11-19 log: hibernia-f14609-090 was still regrouping when its time ran out; its leader kept looking for a regroup point it had no
            // path to (every three minutes, for four hours) and never went to the border keep, so the group never dissolved. The leader of an
            // RvR group that is disbanding goes to the keep, regroup or not (only the RvR disbands: a PvE group never reaches this).
            if (IsLivingLeader(bot) && _groupDirective?.Disbanding == true)
                return LeadToTheBorderKeep(bot, _groupDirective);
            HandleGroupRendezvous(bot, _groupDirective);
            if (bot.CurrentRegionID == _groupDirective.RendezvousRegion &&
                AutonomousRendezvousAttendance.IsAtSlot(new(bot.X, bot.Y, bot.Z),
                    AutonomousBotGroupCoordinator.RendezvousFormationPoint(bot, _groupDirective.GroupId,
                        _groupDirective.Rendezvous,
                        bot.CurrentRegion?.IsDungeon == true || bot.CurrentZone?.IsDungeon == true),
                    bot.CurrentRegion?.IsDungeon == true || bot.CurrentZone?.IsDungeon == true))
            {
                bool resourcesReady = AutonomousGroupRecoveryState.ResourcesReady(bot.HealthPercent, bot.ManaPercent,
                    bot.EndurancePercent, bot.MaxMana > 0);
                if (resourcesReady)
                    bot.WakeRecoveryRest();
                else if (!BotRestRecovery.BlocksRest(bot))
                    bot.BeginRecoveryRest();
                SetStatus(bot, "Formed up at rendezvous", _groupDirective.SharedGoal,
                    "Regrouping after casualties; waiting for every member to return and recover; task timer continues");
            }
            return true;
        }

        /// <summary>Owner 2026-11-27: the PvE-only idle-camp give-up runs on the leader's normal group tick, even when
        /// the party never enters a pull hold. RvR keeps its pull-hold rule in TraceGroupPullHold below.</summary>
        private bool TryGiveUpIdlePveCamp(GameBot bot, AutonomousBotGroupCoordinator.Directive directive)
        {
            if (directive?.IsDynamic != true || directive.Leader != bot ||
                directive.ObjectiveKind != eAutonomousObjectiveKind.GroupPve ||
                directive.Phase != "Grinding" || _camp == null)
                return false;
            long idle = AutonomousBotGroupCoordinator.GroupIdleSeconds(bot);
            if (!AutonomousBotGroupCoordinator.ShouldGiveUpIdlePveCamp(directive.ObjectiveKind, directive.Phase, idle))
                return false;
            string camp = _camp.Id;
            Log.Warn($"AUTONOMOUS_GROUP_IDLE_PVE_CAMP_GIVEN_UP group={directive.GroupId} leader={bot.Name} camp=\"{camp}\" " +
                     $"idleSeconds={idle} size={bot.Group?.MemberCount} {PullerStateText(directive)}");
            _pullHoldSinceTick = 0;
            AutonomousBotGroupCoordinator.RejectUnreachableCamp(bot, camp,
                $"No shared progress for {idle / 60} minutes at the PvE camp; the party chooses another target");
            return true;
        }

        // A party that holds before a pull for three minutes says why, every five minutes (see DescribePullVeto).
        private void TraceGroupPullHold(GameBot bot, AutonomousBotGroupCoordinator.Directive directive)
        {
            long now = GameLoop.GameLoopTime;
            if (_pullHoldSinceTick == 0 || now - _pullHoldLastTick > 60_000)
                _pullHoldSinceTick = now;
            _pullHoldLastTick = now;
            // A party that has made no shared progress for ten minutes in its Grinding phase gives its camp up (see
            // AutonomousBotGroupCoordinator.IdleCampGiveUpSeconds): the individual watchdog does not end it while a failing pull
            // keeps a member in combat.
            if (_camp != null && directive.Phase == "Grinding" && now >= _nextGroupIdleCheckTick)
            {
                _nextGroupIdleCheckTick = now + 10_000;
                long idleNow = AutonomousBotGroupCoordinator.GroupIdleSeconds(bot);
                if (AutonomousBotGroupCoordinator.ShouldGiveUpIdleCamp(directive.Phase, idleNow))
                {
                    string givenUpCamp = _camp.Id;
                    Log.Warn($"AUTONOMOUS_GROUP_IDLE_CAMP_GIVEN_UP group={directive.GroupId} leader={bot.Name} camp=\"{givenUpCamp}\" " +
                             $"idleSeconds={idleNow} size={bot.Group?.MemberCount} {PullerStateText(directive)}");
                    _pullHoldSinceTick = 0;
                    AutonomousBotGroupCoordinator.RejectUnreachableCamp(bot, givenUpCamp,
                        $"No shared progress for {idleNow / 60} minutes at the camp; the party chooses another target");
                    return;
                }
            }
            // Owner 2026-11-06 (Godimund's group stood 7 minutes at Dun Crimthain after the siege, waiting for its complete
            // party, and nothing was logged): an RvR party that holds says why after one minute, every two minutes, with no
            // idle-time condition (the shared-progress clock never reached three minutes there).
            bool rvrHold = directive.ObjectiveKind == eAutonomousObjectiveKind.RvR;
            if (now - _pullHoldSinceTick < (rvrHold ? 60_000 : 180_000) || now < _nextPullHoldTraceTick) return;
            // A leader that is not the puller always waits while the puller fights (43 such lines in 47 minutes, all with no
            // reason): only a party without shared progress (experience, leader moving) for three minutes is worth a line.
            long idle = AutonomousBotGroupCoordinator.GroupIdleSeconds(bot);
            if (idle < 180 && !rvrHold) return;
            _nextPullHoldTraceTick = now + (rvrHold ? 120_000 : 300_000);
            string veto = AutonomousBotGroupCoordinator.DescribePullVeto(bot, out string puller);
            // 2026-10-29: the veto above is the leader's view and read "none" for a party of seven that stood 30 minutes at its
            // camp with no kill after one failed ranged pull; the puller's own view and its pull state say what it waits for.
            string pullerLine = PullerStateText(directive);
            Log.Info($"AUTONOMOUS_GROUP_PULL_HOLD group={directive.GroupId} leader={bot.Name} puller={puller} phase={directive.Phase} " +
                     $"size={bot.Group?.MemberCount} heldSeconds={(now - _pullHoldSinceTick) / 1000} idleSeconds={idle} camp=\"{_camp?.Id}\" " +
                     $"position={bot.X},{bot.Y},{bot.Z} reasons=\"{veto}\" {pullerLine}");
        }

        private long _nextGroupIdleCheckTick;

        private static string PullerStateText(AutonomousBotGroupCoordinator.Directive directive)
        {
            GameBot pullerBot = directive.Puller;
            return pullerBot == null ? "puller=none" :
                $"pullerView=[{AutonomousBotGroupCoordinator.DescribePullerView(pullerBot, out _)}] " +
                $"pullerActivity=\"{pullerBot.PersistentRecord?.Activity}\" pullerMoving={pullerBot.IsMoving} pullerInCombat={pullerBot.InCombat} " +
                $"pullerAt={pullerBot.X},{pullerBot.Y},{pullerBot.Z} {AutonomousDefensivePull.Describe(pullerBot.Group)}";
        }

        // The puller that follows the leader instead of pulling for three minutes says why, every five minutes
        // (see DescribePullerView).
        private void TracePullerFollowing(GameBot bot, AutonomousBotGroupCoordinator.Directive directive)
        {
            long now = GameLoop.GameLoopTime;
            if (_pullerFollowSinceTick == 0 || now - _pullerFollowLastTick > 60_000)
                _pullerFollowSinceTick = now;
            _pullerFollowLastTick = now;
            if (now - _pullerFollowSinceTick < 180_000 || now < _nextPullerFollowTraceTick) return;
            _nextPullerFollowTraceTick = now + 300_000;
            string view = AutonomousBotGroupCoordinator.DescribePullerView(bot, out string designated);
            Log.Warn($"AUTONOMOUS_GROUP_PULLER_FOLLOWS group={directive.GroupId} puller={bot.Name} designated={designated} " +
                     $"followingSeconds={(now - _pullerFollowSinceTick) / 1000} phase={directive.Phase} camp=\"{_camp?.Id}\" " +
                     $"position={bot.X},{bot.Y},{bot.Z} {view}");
        }

        private bool HoldBeforeNewGroupPull(BotBrain brain, GameBot bot)
        {
            if (AutonomousBotGroupCoordinator.CanInitiateNewPull(bot)) return false;
            _groupDirective = AutonomousBotGroupCoordinator.Pulse(bot);
            if (_groupDirective?.IsDynamic != true) return true;
            // Owner 2026-11-22: a group whose time is up leaves for the border keep even while an open
            // regroup vetoes every pull; this hold would otherwise keep its leader standing forever.
            if (AutonomousBotGroupCoordinator.DisbandLeaderMustLeave(_groupDirective.Disbanding, IsLivingLeader(bot)))
                return LeadToTheBorderKeep(bot, _groupDirective);
            if (TrySupportFightingMember(bot, _groupDirective)) return true;
            if (_groupDirective.Phase == "Regrouping")
                return HandleRecoveryRegroup(brain, bot);
            if (AutonomousBotGroupCoordinator.IsAssemblyPhase(_groupDirective.Phase))
                return HandleGroupRendezvous(bot, _groupDirective);
            // Owner 2026-11-20: the party waits here for every member to be at 100% (recoveringBetweenPulls) and this return skips the idle
            // state where the support healers top the party up to 99%; hibernia-e81849-103 stood six minutes at one point while its Druid,
            // with full power, rose from 60% to 77% by itself. Frontier parties only: the PvE hold keeps its own rule.
            if (_groupDirective.ObjectiveKind == eAutonomousObjectiveKind.RvR && brain.TopUpQuietParty())
                return true;
            if (_groupDirective.Leader != bot)
            {
                if (_groupDirective.Puller == bot)
                    TracePullerFollowing(bot, _groupDirective);
                return FollowDynamicGroupLeader(bot, _groupDirective);
            }
            TraceGroupPullHold(bot, _groupDirective);
            bot.StopMovingOnPath();
            bot.StopMoving();
            SetStatus(bot, "Holding group formation", _groupDirective.SharedGoal,
                "Waiting for the complete party before starting another fight; task timer continues");
            return true;
        }

        private bool TravelToGroupRegion(
            GameBot bot,
            AutonomousBotGroupCoordinator.Directive directive,
            ushort targetRegion,
            int targetX,
            int targetY,
            string destinationLabel)
        {
            if (AutonomousRealmRaid.GetView(bot.Group) != null)
            {
                // Expedition muster must use the same tested alternate-exit,
                // floor repair and paired-capital-egress path as normal travel.
                // The old abbreviated meetup path permanently held a bot on
                // the first rejected exit, never trying the other city gate.
                if (GameLoop.GameLoopTime < _expeditionRouteRetry) return true;
                CampDestination previous = _camp;
                _camp = new("realm-expedition-travel", destinationLabel, destinationLabel,
                    targetRegion, targetX, targetY, 0, 50, false, false);
                try { return TravelAcrossRegions(bot); }
                finally { _camp = previous; }
            }
            // Owner 2026-11-01: "i viaggi tra reami diversi passano sempre per il teletrasporto!" Between two frontiers
            // there is no walkable edge at all - the only region points leave a frontier for its capital or for a
            // frontier dungeon - so the crossing search could only fail and leave the party REPLANNING forever.
            bool betweenFrontiers = bot.CurrentRegionID != targetRegion &&
                bot.CurrentRegionID is 1 or 100 or 200 && targetRegion is 1 or 100 or 200;
            if (betweenFrontiers &&
                TryFrontierTransport(bot, new("frontier-passage", destinationLabel, "frontier",
                    targetRegion, targetX, targetY, bot.Z, 50, false, true)))
                return true;
            if (betweenFrontiers)
            {
                // Owner 2026-11-02: "i raduni in altre frontiere devono SEMPRE passare dai portali". No walkable edge
                // exists between two frontiers, so a party that cannot board yet holds at the teleporter instead of
                // searching a road that does not exist and reporting the rendezvous as unreachable.
                bot.StopMovingOnPath();
                bot.StopMoving();
                SetStatus(bot, "Waiting at the frontier teleporter", directive.SharedGoal,
                    $"Every crossing to {destinationLabel} goes through the teleporter; holding until the passage is boardable");
                return true;
            }

            DbZonePoint crossing = FindNextCrossing(bot, targetRegion, targetX, targetY);
            if (crossing == null)
            {
                SetStatus(bot, "Replanning group rendezvous", directive.SharedGoal,
                    $"No legal region connection currently reaches the party's {destinationLabel}");
                return true;
            }

            if (FollowDarknessFallsHomeExit(bot, crossing)) return true;
            if (TryTownTeleportAcross(bot, crossing, targetRegion, targetX, targetY, bot.Z)) return true;

            if (TryRepairAuditedCrossingSource(bot, crossing))
                return true;

            int distance = Distance(bot.X, bot.Y, crossing.SourceX, crossing.SourceY);
            if (AtRegionCrossing(bot, crossing, distance))
            {
                bot.StopMovingOnPath();
                bot.StopMoving();
                if (!AutonomousBotGroupCoordinator.CanCrossDungeonEntrance(bot, directive, crossing,
                        out string dungeonWait))
                {
                    SetStatus(bot, "Staging outside dungeon", directive.SharedGoal, dungeonWait,
                        directive.Camp?.MonsterName ?? string.Empty, directive.Camp?.ZoneName ?? string.Empty);
                    return true;
                }
                if (!IsRegionPointAccessible(bot.Realm, crossing.TargetRegion, crossing.TargetX, crossing.TargetY) ||
                    !IsRegionEdgeAccessible(bot.Realm, crossing.SourceRegion, crossing.TargetRegion) ||
                    !AutonomousZonePointArrival.TryResolve(crossing, out Vector3 arrival) ||
                    !bot.MoveTo(crossing.TargetRegion, (int)arrival.X, (int)arrival.Y, (int)arrival.Z, crossing.TargetHeading))
                {
                    SetStatus(bot, "Replanning group rendezvous", directive.SharedGoal,
                        "The authoritative zone connection was unavailable; the route will be recalculated");
                    return true;
                }
                AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Movement);
                _nextMoveOrderTick = GameLoop.GameLoopTime + 1200;
                return true;
            }

            Vector3 rawWaypoint = CrossingApproachPoint(crossing);
            if (!TryResolveConnectedApproach(bot, rawWaypoint, CrossingApproachRadius(crossing), out Vector3 waypoint))
            {
                AutonomousBotGroupCoordinator.ReportUnreachableRendezvous(bot, directive.GroupId,
                    $"Zone connection {crossing.Id} has no connected approach from the current surface");
                ResetRouteOrderState();
                return true;
            }
            if (TryBeginFasterStableRoute(bot, waypoint, $"the {destinationLabel} connection"))
                return true;
            IssuePath(bot, waypoint, preciseArrival: true);
            SetStatus(bot, "Meeting up with group", directive.SharedGoal,
                $"Traveling independently to the next legal {destinationLabel} connection; {distance:N0} units remain");
            return true;
        }

        /// <summary>Within this of its slot a party member formation-follows its leader; farther away it paths there first.</summary>
        public const int FormationFollowReach = 2_500;

        private long _nextFollowRepath;

        /// <summary>
        /// Owner 2026-11-13: the formation follow of the movement service cannot cross a zone border farther than
        /// AutonomousGroupFormationFollow.BorderWalkDistance (paths are planned inside one zone and an autonomous bot pauses on a
        /// destination in another), and the AI turn used to leave every follower within FormationFollowReach to it: 420 of the 423
        /// stalls between two zones of 2026-11-13 stood between 600 and 2,500 units from the leader. Such a follower plans the
        /// crossing itself (IssuePath).
        /// </summary>
        private static bool MustPlanBorderCrossing(GameBot bot, GameBot leader, Vector3 formation)
        {
            Zone own = bot.CurrentZone;
            return AutonomousGroupFormationFollow.MustPlanBorderCrossing(
                bot.CurrentRegion?.GetZone((int)formation.X, (int)formation.Y) == own,
                leader.CurrentZone == own, bot.GetDistanceTo(leader));
        }

        private bool FollowDynamicGroupLeader(GameBot bot, AutonomousBotGroupCoordinator.Directive directive)
        {
            // Owner 2026-12-05: a crew working the engine does not follow the formation.
            if (AutonomousSiegeJobs.IsSiegeOperator(bot))
                return true;
            GameBot leader = directive.Leader;
            if (leader == null || !leader.IsAlive)
                return true;

            // A member put on the rendezvous (straggler) forgets the route it followed from where it stood.
            if (bot.TempProperties.GetProperty<bool>(AutonomousBotGroupCoordinator.StragglerRouteResetKey))
            {
                bot.TempProperties.RemoveProperty(AutonomousBotGroupCoordinator.StragglerRouteResetKey);
                ResetRouteOrderState();
            }

            // A member stalled for minutes (a pocket of the navigation mesh) is brought to its leader.
            if (AutonomousGroupMemberStall.TryRecoverToLeader(bot, leader))
            {
                ResetRouteOrderState();
                return true;
            }

            if (directive.ObjectiveKind == eAutonomousObjectiveKind.GroupPve && directive.Camp != null &&
                bot.CurrentRegionID != leader.CurrentRegionID)
            {
                DbZonePoint leaderCrossing = FindNextCrossing(leader, directive.Camp.RegionId,
                    directive.Camp.X, directive.Camp.Y);
                if (leaderCrossing?.TargetRegion == bot.CurrentRegionID)
                {
                    bot.StopMovingOnPath();
                    bot.StopMoving();
                    SetStatus(bot, "Waiting for group leader after crossing", directive.SharedGoal,
                        "Holding the arrival side of the real portal until the leader joins the party");
                    return true;
                }
            }

            // Owner 2026-11-01: a member reaches the rendezvous on its own, but the party leaves the rendezvous behind its
            // leader. A member used to copy the leader's passage and cross alone while the leader was still holding the
            // town, and between two frontiers there is no walk back - the party stayed split for the rest of the run and
            // seven bots stood on the arrival pad while their leader stood at Druim Ligen.
            if (directive.ObjectiveKind == eAutonomousObjectiveKind.RvR &&
                AutonomousBotGroupCoordinator.MemberMayCrossAlone(directive.Phase) &&
                leader.TempProperties.GetProperty<AutonomousFrontierTransport.Request>(AutonomousFrontierTransport.RequestKey) is { } passage &&
                leader.CurrentRegion == bot.CurrentRegion && passage.Passage.Region != bot.CurrentRegionID &&
                TryFrontierTransport(bot,new("frontier-passage",passage.Passage.Location.Name,"frontier",
                    passage.Passage.Region,passage.Passage.Location.X,passage.Passage.Location.Y,passage.Passage.Location.Z,50,false,true)))
                return true;

            // Owner 2026-11-02: a frontier member changes region through the passage, never by walking: a warband camp
            // must not send it into TravelAcrossRegions for a border it cannot cross on foot.
            if (directive.ObjectiveKind != eAutonomousObjectiveKind.RvR &&
                directive.Camp != null && bot.CurrentRegionID != directive.Camp.RegionId)
            {
                DbZonePoint crossing = FindNextCrossing(bot, directive.Camp.RegionId,
                    directive.Camp.X, directive.Camp.Y);
                if (bot.CurrentRegionID != leader.CurrentRegionID || crossing == null ||
                    Distance(bot.X, bot.Y, crossing.SourceX, crossing.SourceY) <=
                        AutonomousDungeonPolicy.DungeonEntranceStagingRadius)
                    return TravelAcrossRegions(bot);
                // Away from the actual crossing, follow the leader's corridor
                // below rather than independently racing toward the dungeon.
            }
            // Warbands have no PvE camp. Follow the leader through a legal
            // region edge instead of issuing its coordinates in the wrong region.
            if ((directive.Camp == null || directive.ObjectiveKind == eAutonomousObjectiveKind.RvR) &&
                bot.CurrentRegionID != leader.CurrentRegionID)
                return TravelToGroupRegion(bot, directive, leader.CurrentRegionID,
                    leader.X, leader.Y, "warband leader");

            // Every follower probes its actual dungeon corridor. The designated
            // tank (or leader when no tank exists) owns a voluntary blocker
            // pull; all others hold formation until contact wakes group assist.
            if (bot.CurrentZone?.IsDungeon == true &&
                GuardDungeonTravel(bot, new Vector3(leader.X, leader.Y, leader.Z)))
                return true;

            // Formed PvE parties keep walking together. Individual horse rides
            // are still available during the initial town rendezvous.
            Vector3 strategicDestination = directive.Camp == null
                ? new Vector3(leader.X, leader.Y, leader.Z)
                : new Vector3(directive.Camp.X, directive.Camp.Y, directive.Camp.Z);
            // Owner 2026-11-01: only the leader may take an independent route (a town teleporter, a plotted leg). A member
            // that took one every turn released its formation follow, the next turn re-issued it, and the party visibly
            // jerked once per second instead of walking behind its leader.
            if (directive.ObjectiveKind != eAutonomousObjectiveKind.GroupPve && bot == leader &&
                TryBeginFasterStableRoute(bot, strategicDestination,
                    directive.Camp?.ZoneName ?? "the group leader"))
                return true;

            bool tight = leader.CurrentRegion?.IsDungeon == true || leader.CurrentZone?.IsDungeon == true;
            // Aim around where the leader is about to be, not where it was
            // (smooth group travel from the stefanrows/OfflineDAoC fork).
            Vector3 formationCenter = leader.IsMoving && !tight ? AutonomousGroupMotion.PredictLeader(leader) : new(leader.X, leader.Y, leader.Z);
            Vector3 formation = AutonomousBotGroupCoordinator.FormationPoint(bot, formationCenter, tight);
            // Owner 2026-11-01: this member is walking toward the objective with its party; the upkeep code reads the mark
            // so a party on the march does not stop for a buff (see TryMaintainTravelAndClassBuffs).
            AutonomousGroupMarchRoster.MarkMarching(bot, GameLoop.GameLoopTime);
            // Close the gap on the move so the party travels as one unit instead of the leader stopping for
            // formation: a member behind its slot runs a flat 20% faster (owner 2026-12-05, AutonomousGroupPace).
            if (bot.CurrentRegionID == leader.CurrentRegionID)
                AutonomousGroupPace.BeginMemberChase(bot, leader, formation - formationCenter);
            else
                AutonomousGroupPace.EndMemberChase(bot);
            if (bot.CurrentRegionID != leader.CurrentRegionID)
            {
                // Never teleport a persistent group member to catch its leader.
                // If this member is already in the shared camp region, it holds
                // or advances there while the others finish their own routes.
                Vector3 independentFormation = directive.Camp == null
                    ? strategicDestination
                    : AutonomousBotGroupCoordinator.FormationPoint(bot, strategicDestination, tight);
                if (Vector3.DistanceSquared(new(bot.X, bot.Y, bot.Z), independentFormation) > 60 * 60)
                    IssuePath(bot, independentFormation);
                else
                {
                    bot.StopMovingOnPath();
                    bot.StopMoving();
                }
            }
            else if (!MustPlanBorderCrossing(bot, leader, formation) &&
                     Vector3.DistanceSquared(new(bot.X, bot.Y, bot.Z), formation) < FormationFollowReach * FormationFollowReach)
            {
                // Move as one unit: the movement service keeps this slot around the leader between AI turns,
                // walking or standing, like companions follow their player (AutonomousGroupFormationFollow).
                AutonomousGroupFormationFollow.Ensure(bot, leader, formationCenter, formation, tight);
                AutonomousGroupPace.ConfirmMemberChase(bot, true);
            }
            else if (AutonomousMarchRepath.ShouldReplan(bot.IsMoving, GameLoop.GameLoopTime, _nextFollowRepath))
            {
                // Owner 2026-11-09: a member far from its slot replanned the whole route on every turn toward a point that moves with
                // the leader (700-1,700 ms long ticks in musters). One already walking keeps its route for a few seconds; one that
                // stands replans at once.
                _nextFollowRepath = GameLoop.GameLoopTime + AutonomousMarchRepath.NextDelayMilliseconds(bot.ObjectID);
                IssuePath(bot, formation, retargetWhileMoving: true);
                AutonomousGroupPace.ConfirmMemberChase(bot, true);
            }
            // No new order this turn: the member keeps the bonus only on the order its follow gave before.
            AutonomousGroupPace.ConfirmMemberChase(bot, false);
            // Owner 2026-11-02: a frontier patrol walked Emain reading "the party clears dungeon threats before
            // advancing", and its phase column still said "Boarding frontier teleporter" minutes after the crossing.
            SetStatus(bot, AutonomousGroupStatusText.TravelingInFormation, directive.SharedGoal,
                AutonomousGroupStatusText.Formation(leader.Name, directive.ObjectiveKind,
                    directive.Camp?.IsDungeon == true),
                directive.Camp?.MonsterName ?? string.Empty, directive.Camp?.ZoneName ?? string.Empty);
            // The phase is written only where a status is written with SetRvrStatus, so once the party stopped boarding
            // it kept the last boarding text. On the frontier the phase is the activity (same rule as SetRvrStatus).
            if (bot.PersistentRecord != null && directive.ObjectiveKind == eAutonomousObjectiveKind.RvR)
                bot.PersistentRecord.ObjectivePhase = AutonomousGroupStatusText.TravelingInFormation;
            return true;
        }


        /// <summary>
        /// Owner 2026-11-25: in a battle, a defender's or the third realm's group moves as one body: the leader keeps its
        /// keep/defense road and waits for its members (HoldForOwnGroup); every member follows the leader as on patrol. The
        /// attacker's own assault march already does this and is left alone.
        /// </summary>
        private bool FollowGroupLeaderInBattle(GameBot bot, CampDestination destination, int arrivalRadius)
        {
            if (_groupDirective?.IsDynamic != true || _groupDirective.Leader is not { IsAlive: true } leader ||
                leader == bot || destination == null || GameRelic.IsPlayerCarryingRelic(bot) ||
                AutonomousBotGroupCoordinator.IsAssembling(bot))
                return false;
            string forceId = bot.TempProperties.GetProperty<string>("RvrEventForce") ?? $"rvr-{bot.DatabaseID}";
            long now = GameLoop.GameLoopTime;
            if (!AutonomousRvrEventLayer.IsBattleForce(forceId, now) ||
                AutonomousRvrEventLayer.IsAttackingForce(forceId, bot.Realm, now))
                return false;
            bool leaderStillTravelling = leader.CurrentRegionID != destination.RegionId ||
                Vector2.Distance(new(leader.X, leader.Y), new(destination.X, destination.Y)) > arrivalRadius;
            if (leaderStillTravelling || leader.CurrentRegionID != bot.CurrentRegionID ||
                bot.GetDistanceTo(leader) > AutonomousGroupPace.CompactTrailRadius)
                return FollowDynamicGroupLeader(bot, _groupDirective);
            return false;
        }

        /// <summary>Owner 2026-11-25: the leader of a defending or third-realm group holds the road for its members with the
        /// same 600/300 rule as a patrol, and goes to help a member that fights.</summary>
        private bool HoldGroupLeaderInBattle(GameBot bot, CampDestination destination)
        {
            if (_groupDirective?.IsDynamic != true || _groupDirective.Leader != bot || destination == null ||
                GameRelic.IsPlayerCarryingRelic(bot) || AutonomousBotGroupCoordinator.IsAssembling(bot))
                return false;
            string forceId = bot.TempProperties.GetProperty<string>("RvrEventForce") ?? $"rvr-{bot.DatabaseID}";
            long now = GameLoop.GameLoopTime;
            if (!AutonomousRvrEventLayer.IsBattleForce(forceId, now) ||
                AutonomousRvrEventLayer.IsAttackingForce(forceId, bot.Realm, now))
                return false;
            AbstractGameKeep keep = GameServer.KeepManager.GetKeepsOfRegion(bot.CurrentRegionID)
                .FirstOrDefault(candidate => $"rvr-keep-{candidate.KeepID}" == destination.Id ||
                    $"rvr-roam-{candidate.KeepID}" == destination.Id);
            return keep != null && HoldForOwnGroup(bot, keep, destination.Id);
        }

        private static CampDestination FromSharedCamp(AutonomousBotGroupCoordinator.SharedCamp camp) =>
            new(camp.Id, camp.MonsterName, camp.ZoneName, camp.RegionId, camp.X, camp.Y, camp.Z, 1, camp.IsDungeon, camp.IsFrontier, TargetLevel: camp.TargetLevel);

        private static AutonomousBotGroupCoordinator.SharedCamp ToSharedCamp(CampDestination camp) =>
            new(camp.Id, camp.MonsterName, camp.ZoneName, camp.RegionId, camp.X, camp.Y, camp.Z, camp.IsDungeon, camp.IsFrontier, camp.TargetLevel);

        /// <summary>
        /// Owner 2026-12-03: a solo RvR bot waiting for an objective (an ambush point or the next frontier review) used to
        /// stay in the autonomous recovery window without the recovery lock, so it received only the native slow
        /// regeneration. When it is stationary, out of combat and below the rest thresholds, start the real recovery rest
        /// and keep it until every used pool is full; enemies, casts and movement wake it as for any other rest.
        /// </summary>
        private bool HoldSoloRvrRecovery(GameBot bot)
        {
            if (bot == null || bot.Group != null || !bot.IsAutonomousWorldBot || bot.IsTemporaryGroupHelper ||
                !bot.IsAlive || bot.IsOnStableMasterRoute || bot.IsOnHorse || bot.IsUnderwater ||
                (bot.Flags & GameNPC.eFlags.FLYING) != 0)
            {
                _soloRvrResting = false;
                return false;
            }

            bool blocked = BotRestRecovery.BlocksRest(bot) || bot.HasHostileTarget;
            bool shouldRest = AutonomousRestPolicy.ShouldRest(
                atRestPoint: true,
                moving: bot.IsMoving,
                inCombat: blocked,
                alreadyResting: bot.IsRecoveryResting,
                healthPercent: bot.HealthPercent,
                manaPercent: bot.ManaPercent,
                endurancePercent: bot.EndurancePercent,
                usesPower: bot.MaxMana > 0);

            if (!shouldRest)
            {
                _soloRvrResting = false;
                if (bot.IsRecoveryResting)
                    bot.WakeRecoveryRest();
                return false;
            }

            if (!bot.BeginRecoveryRest())
            {
                _soloRvrResting = false;
                return false;
            }

            _soloRvrResting = true;
            SetRvrStatus(bot, "Recovering before the next RvR move", "Rest until fully recovered",
                $"HP {bot.HealthPercent}% power {bot.ManaPercent}% endurance {bot.EndurancePercent}%");
            return true;
        }

        private bool ExecuteRvr(BotBrain brain, GameBot bot)
        {
            if (HoldSoloRvrRecovery(bot))
                return true;

            bool dynamicWarband = _groupDirective?.IsDynamic == true &&
                                  _groupDirective.ObjectiveKind == eAutonomousObjectiveKind.RvR;
            string forceId = dynamicWarband ? _groupDirective.GroupId : $"rvr-{bot.DatabaseID}";
            bot.TempProperties.SetProperty("RvrEventForce", forceId);
            bool battleActive = AutonomousRvrEventLayer.IsBattleForce(forceId, GameLoop.GameLoopTime);
            var committedPlan = AutonomousRvrEventLayer.KeepPlan(forceId, bot.Realm, GameLoop.GameLoopTime);
            // Owner 2026-12-01: a wipe or withdrawal removes the force from the event, but the rvr-roam- destination
            // still maps to the live keep event. Clear it explicitly instead of patrolling a fight the force has left.
            // Owner 2026-12-06: a committed defense with no valid floor plan also has no plan to keep; never patrol an
            // old air point after the roam-post computation refused every floor.
            if (committedPlan == null && _rvrDestination != null && _rvrSharedEvent)
            {
                _rvrDestination = null;
                _rvrApproachDestination = null;
                _rvrSharedEvent = false;
                _nextRvrPlanReview = 0;
                if (_rvrIntent == AutonomousRvrEventLayer.Intent.DefendEvent)
                {
                    _rvrIntent = AutonomousRvrEventLayer.Intent.Roam;
                    bot.TempProperties.SetProperty("RvrWarbandIntent", (int)_rvrIntent);
                }
            }
            if (committedPlan != null)
            {
                if (bot.TempProperties.GetProperty<AutonomousFrontierTransport.Request>(AutonomousFrontierTransport.RequestKey) is { } oldPassage &&
                    (oldPassage.Passage.Region!=committedPlan.RegionId || bot.CurrentRegionID==committedPlan.RegionId))
                    bot.TempProperties.RemoveProperty(AutonomousFrontierTransport.RequestKey);
                bool destinationChanged = _rvrDestination == null ||
                    _rvrDestination.Id != committedPlan.TargetId ||
                    _rvrDestination.X != committedPlan.X ||
                    _rvrDestination.Y != committedPlan.Y ||
                    _rvrDestination.Z != committedPlan.Z;
                if (destinationChanged)
                {
                    _rvrApproachDestination = null;
                    _patrolDestination = null;
                    _nextMoveOrderTick = 0;
                }
                _rvrDestination = new(committedPlan.TargetId, committedPlan.Name, committedPlan.Name,
                    committedPlan.RegionId, committedPlan.X, committedPlan.Y, committedPlan.Z, 1, false, true);
                _rvrSharedEvent = true;
                _rvrIntent = committedPlan.Intent;
                bot.TempProperties.SetProperty("RvrWarbandIntent", (int)_rvrIntent);
            }
            var rally = AutonomousRvrEventLayer.GetRallyOrder(forceId, bot.Realm, GameLoop.GameLoopTime);
            // A marching army's siege operators set up rams, catapults and trebuchets as soon as they reach
            // the keep instead of waiting at rally posts for the battle to be declared. Siege jobs ran only
            // after the battle started, and no bot had ever deployed a siege weapon (logs since 2026-10-02).
            // Owner 2026-12-08: a raid's operators wait with the army for the battle (AutonomousRvrEventLayer.SiegeJobsBeforeBattle).
            if (rally != null && !rally.HomeMuster && rally.Leg == null && bot.Realm == rally.Attacker &&
                AutonomousRvrEventLayer.SiegeJobsBeforeBattle(rally.RaidId) && TryRunSiegeJob(bot)) return true;
            if (rally != null) return HandleSiegeRally(bot, forceId, rally);
            if (committedPlan == null && dynamicWarband && _groupDirective.Leader != bot && _groupDirective.Leader != null)
                _rvrIntent = (AutonomousRvrEventLayer.Intent)_groupDirective.Leader.TempProperties
                    .GetProperty<int>("RvrWarbandIntent", (int)AutonomousRvrEventLayer.Intent.Roam);
            if (!battleActive && !(dynamicWarband && _groupDirective.GroupCombatActive) && HoldBeforeNewGroupPull(brain, bot))
                return true;
            if (!battleActive && !dynamicWarband && !GameRelic.IsPlayerCarryingRelic(bot) && !StageSoloRvrAtBorderKeep(bot))
                return true;

            // Native keep/relic events remove resolved objectives immediately.
            // Release this controller's stale destination on its next AI pulse,
            // rather than letting it march toward a captured or timed-out site.
            if (_rvrSharedEvent && _rvrDestination != null &&
                (!AutonomousRvrEventLayer.IsTargetActive(_rvrDestination.Id, GameLoop.GameLoopTime) ||
                 AutonomousRvrEventLayer.IsAvoided(forceId, _rvrDestination.Id, GameLoop.GameLoopTime)))
            {
                _rvrDestination = null;
                _rvrApproachDestination = null;
                _rvrSharedEvent = false;
                _nextRvrPlanReview = 0;
                if (_rvrIntent == AutonomousRvrEventLayer.Intent.DefendEvent)
                {
                    _rvrIntent = AutonomousRvrEventLayer.Intent.Roam;
                    bot.TempProperties.SetProperty("RvrWarbandIntent", (int)_rvrIntent);
                }
            }

            // RvR has no PvE puller. Every cohesive member can acquire a local
            // target, with pressure spread over the closest visible enemies.
            if (TryRunSiegeJob(bot)) return true;
            // Owner 2026-11-02: the formation is the leash as well. A member that chases a target past the pickup radius
            // drops it, clears the aggro and walks back to the leader instead of dragging the party apart.
            if (dynamicWarband && _groupDirective != null && _groupDirective.Leader != null &&
                _groupDirective.Leader != bot &&
                _groupDirective.Leader.CurrentRegionID == bot.CurrentRegionID &&
                AutonomousRvrPickup.MemberReturnsToFormation(bot.GetDistanceTo(_groupDirective.Leader)) &&
                (bot.InCombat || bot.IsAttacking || brain.HasAggro))
            {
                bot.StopAttack();
                bot.TargetObject = null;
                brain.ClearAggroList();
                brain.FSM.SetCurrentState(eFSMStateType.IDLE);
                return FollowDynamicGroupLeader(bot, _groupDirective);
            }
            // Owner 2026-11-02: the leader has the same leash - chasing must never cost it the party, so past the radius
            // from its nearest living member it drops the target and walks back to them.
            if (dynamicWarband && _groupDirective != null && _groupDirective.Leader == bot &&
                (bot.InCombat || bot.IsAttacking || brain.HasAggro) &&
                NearestLivingMember(bot) is { } closest &&
                AutonomousRvrPickup.LeaderMustReturn(bot.GetDistanceTo(closest)))
            {
                bot.StopAttack();
                bot.TargetObject = null;
                brain.ClearAggroList();
                brain.FSM.SetCurrentState(eFSMStateType.IDLE);
                IssuePath(bot, new Vector3(closest.X, closest.Y, closest.Z), retargetWhileMoving: true);
                SetStatus(bot, "Returning to the party", _groupDirective.SharedGoal,
                    $"The chase was taking the leader away from {closest.Name}; walking back to the party");
                return true;
            }
            GameLiving enemy = FindRvrTarget(bot);
            if (enemy != null || battleActive) LogHealerStation(bot, enemy);
            if (enemy != null && battleActive && HoldSiegeBackLine(bot, enemy))
                return true;
            if (enemy != null && battleActive && KeepsSiegeBackLine(bot, enemy))
                enemy = null;
            if (enemy != null)
            {
                // A support healer on its way to its place in the party keeps walking (BotBrain.PerformStationSupport),
                // and so does a caster or healer escaping a melee enemy (RvR fight module, BotBrain.RvrEscaping), and a melee
                // attacker stepping round its target (BotBrain.RvrFlanking), and a caster stepping aside at the start of an inc
                // (BotBrain.RvrSpreading).
                if (!brain.WalkingToStation && !brain.RvrEscaping && !brain.RvrFlanking && !brain.RvrSpreading)
                {
                    bot.StopMovingOnPath();
                    bot.StopMoving();
                }
                bot.TargetObject = enemy;
                AutonomousBotGroupCoordinator.MarkCombatObserved(bot.Group);
                brain.AddToAggroList(enemy, Math.Max(100, enemy.EffectiveLevel * 12));
                brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
                eAutonomousRvrPhase phase = AutonomousRvrObjectiveState.ForTarget(enemy);
                SetRvrStatus(bot, phase.ToString(), "Live RvR target in awareness range", enemy.Name);
                return false;
            }

            // Owner 2026-11-02: "il leader deve dare supporto a chi è in combat". With no enemy of its own the
            // leader used to stop and wait for the party; if a comrade is fighting it now walks to that fight.
            if (dynamicWarband && _groupDirective?.Leader == bot &&
                AutonomousGroupCombat.ComradeInCombat(bot, GameLoop.GameLoopTime) is { } supported)
            {
                IssuePath(bot, new Vector3(supported.X, supported.Y, supported.Z), retargetWhileMoving: true);
                SetStatus(bot, $"Supporting {supported.Name} in combat", _groupDirective.SharedGoal,
                    $"{supported.Name} is fighting; the leader goes to support it");
                return true;
            }

            // Owner 2026-11-02: "se durante un combattimento alcuni membri del gruppo non sono in combat devono dare
            // supporto a chi è in combat". RvR combat is distributed member by member - HandleGroupCombatAndRecovery is
            // skipped for it on purpose - so an idle member beside a fight has to be sent there from here. This is the
            // only RvR path that reaches a member during a normal march.
            if (_groupDirective != null && _groupDirective.Leader != bot && !bot.InCombat && !bot.IsAttacking &&
                AutonomousGroupCombat.ComradeInCombat(bot, GameLoop.GameLoopTime,
                    AutonomousGroupCombat.CompanionSupportRadius) is { } ally)
            {
                DiagnoseSupportWithoutTarget(bot, ally);
                IssuePath(bot, new Vector3(ally.X, ally.Y, ally.Z), retargetWhileMoving: true);
                SetStatus(bot, $"Supporting {ally.Name} in combat", _groupDirective.SharedGoal,
                    $"{ally.Name} is fighting; the member goes to support it");
                return true;
            }

            // Owner 2026-11-17: a patrol leader that has stopped waits for its party's buffs before it goes on.
            // A battle ends the wait (logs 2026-11-17: it stayed open through fights of up to 223 s).
            if (dynamicWarband && _groupDirective.Leader == bot)
            {
                if (battleActive) EndBuffHold(bot);
                else if (HoldForBuffsAtStop(bot, "patrol")) return true;
            }
            // Owner 2026-11-25: the patrol leader waits for a member that falls behind with the same 600/300 hold as every
            // other group travel. The helper leaves the initial rendezvous to the caller.
            if (!battleActive && dynamicWarband && _groupDirective.Leader == bot &&
                TryRvrGroupTravel(bot, _rvrDestination))
                return true;

            // The leader owns navigation and the single siege operator role.
            // Followers fight independently above, otherwise they keep the
            // warband together around that leader.
            if (!battleActive && dynamicWarband && _groupDirective.Leader != bot && !GameRelic.IsPlayerCarryingRelic(bot))
            {
                // The member always goes through the helper; it follows the leader also during the initial rendezvous.
                return TryRvrGroupTravel(bot, _rvrDestination);
            }

            GameRelic carriedRelic = bot.TempProperties.GetProperty<GameRelic>(GameRelic.PLAYER_CARRY_RELIC_WEAK);
            if (carriedRelic?.CurrentCarrier == bot)
            {
                GameRelicPad home = RelicMgr.GetPadsSnapshot().FirstOrDefault(pad =>
                    pad.Realm == bot.Realm && pad.PadType == carriedRelic.RelicType && pad.MountedRelics.Count < 3);
                if (home == null)
                {
                    SetRvrStatus(bot, "Relic return blocked", "Protect the carried relic", "No matching home shrine is available");
                    return true;
                }
                if (bot.IsWithinRadius(home, 250) && carriedRelic.RelicPadTakesOver(home, false))
                {
                    _rvrDestination = null;
                    SetRvrStatus(bot, "Relic captured", "Relic delivered to the home shrine", carriedRelic.Name);
                    return true;
                }
                SetRvrStatus(bot, "Returning relic", "Escort the real relic to its home shrine", home.Name);
                CampDestination homeDestination = new("relic-home", home.Name,
                    home.CurrentZone?.Description ?? "home shrine", home.CurrentRegionID, home.X, home.Y, home.Z, 50,
                    false, true);
                if (TryRvrRelicGroupTravel(bot, homeDestination)) return true;
                return TravelRvrObjective(bot, homeDestination);
            }

            if (_rvrDestination?.Id.StartsWith("rvr-relic-carrier-", StringComparison.Ordinal) == true)
            {
                GameRelic escorted = RelicMgr.GetRelics().FirstOrDefault(relic =>
                    RelicObjectiveId(relic) == _rvrDestination.Id);
                GameLiving carrier = escorted?.CurrentCarrier;
                if (carrier?.IsAlive == true)
                {
                    _rvrDestination = _rvrDestination with { RegionId = carrier.CurrentRegionID, X = carrier.X, Y = carrier.Y, Z = carrier.Z };
                    SetRvrStatus(bot, carrier.Realm == bot.Realm ? "Escorting relic" : "Intercepting relic", escorted.Name, carrier.Name);
                    if (carrier.Realm == bot.Realm && bot.IsWithinRadius(carrier, 450))
                    {
                        bot.StopMovingOnPath();
                        bot.StopMoving();
                        return true;
                    }
                    if (TryRvrGroupTravel(bot, _rvrDestination)) return true;
                    return TravelRvrObjective(bot, _rvrDestination);
                }
                if (escorted is { IsMounted: false, ObjectState: GameObject.eObjectState.Active })
                {
                    _rvrDestination = _rvrDestination with { RegionId = escorted.CurrentRegionID, X = escorted.X, Y = escorted.Y, Z = escorted.Z };
                    if (bot.IsWithinRadius(escorted, WorldMgr.INTERACT_DISTANCE))
                    {
                        bot.StopMovingOnPath();
                        bot.StopMoving();
                        escorted.TryPickup(bot);
                    }
                    else TravelRvrObjective(bot, _rvrDestination);
                    SetRvrStatus(bot, "Recovering dropped relic", escorted.Name, "Recovering the real dropped item for the realm");
                    return true;
                }
                _rvrDestination = null;
            }

            // Owner 2026-11-02: a member that released waits at its frontier keep, so the leader goes for it with the
            // party behind it on the very next pulse - not at the next planning review, up to ninety seconds later,
            // which is how a party used to march away from a casualty that was standing at the keep.
            // Owner 2026-11-02: "bisogna che il recupero di quelli in attesa al keep sia fatto dal capo corrente". The
            // directive's leader can go stale - after a wipe and three deaths of the leader, albion-3fdd74-049 walked on
            // with Maraenenlyn alive while the directive still named a corpse, so nobody ran the fetch and Alderfrey sat
            // at the keep for eleven minutes with every comrade alive. The living leader of the party is what counts.
            // Owner 2026-11-03: "se il gruppo è fuori combat e ci sono membri al keep che aspettano allora deve andare a
            // prenderli": the pickup is a step of the leader's decision chain, taken when no member of the party fights.
            // Owner 2026-11-14: the time of the group is up. The destination of the leader is the nearest border keep; the party
            // follows it as on any march and the coordinator dissolves the group when everybody is there.
            if (IsLivingLeader(bot) && _groupDirective?.Disbanding == true)
                return LeadToTheBorderKeep(bot, _groupDirective);

            if (IsLivingLeader(bot) && !AutonomousRvrEventLayer.IsEventForce(forceId, GameLoop.GameLoopTime) &&
                !AutonomousGroupCombat.AnyHoldsGroup(bot.Group.GetMembersInTheGroup().OfType<GameBot>(), bot, GameLoop.GameLoopTime) &&
                TryFetchReleasedMember(bot, out CampDestination pickup))
            {
                // Owner 2026-11-25: the fetch keeps the party at 600/300 through the same helper.
                if (TryRvrGroupTravel(bot, pickup)) return true;
                return TravelRvrObjective(bot, pickup);
            }

            // A keep roam anchor turns the leader around before the anchor:
            // 250 units from an own post (400 outside the gate), 500 from an
            // enemy post (1,500 outside). Other roams keep 1,250; an ambush
            // rectangle point uses its 300-unit arrival radius.
            bool ambushPoint = _rvrDestination != null && AutonomousRvrAmbushAreas.IsAmbushPoint(_rvrDestination.Id);
            int arrivalRadius = ambushPoint ? AutonomousRvrAmbushAreas.ArrivalRadius : CampArrivalRadius;
            if (!ambushPoint && _rvrDestination?.Id.StartsWith("rvr-roam-", StringComparison.Ordinal) == true)
            {
                AbstractGameKeep roamKeep = GameServer.KeepManager.GetKeepsOfRegion(bot.CurrentRegionID)
                    .FirstOrDefault(keep => $"rvr-roam-{keep.KeepID}" == _rvrDestination.Id);
                arrivalRadius = roamKeep != null && roamKeep.Realm == bot.Realm
                    ? AutonomousRvrEventLayer.RvrRoamOwnReachRadius
                    : AutonomousRvrEventLayer.RvrRoamEnemyReachRadius;
            }
            bool atDestination = _rvrDestination != null && _rvrDestination.RegionId != 0 &&
                bot.CurrentRegionID == _rvrDestination.RegionId &&
                Distance(bot.X, bot.Y, _rvrDestination.X, _rvrDestination.Y) <= arrivalRadius;
            long now = GameLoop.GameLoopTime;
            bool inFight = brain.HasAggro || bot.InCombat;
            // Owner 2026-11-26: a solo ambusher that reaches a rectangle point while stealthed holds it for 45 seconds before the
            // next point. The event layer holds the same point until the controller's 300-unit arrival radius, so the 90-second
            // review cannot move it early.
            if (AutonomousRvrAmbushAreas.PausesAtPoint(ambushPoint, bot.Group == null, bot.IsStealthed, atDestination, inFight))
            {
                if (_ambushPauseUntil == 0)
                {
                    _ambushPauseUntil = now + AutonomousRvrAmbushAreas.PatrolPauseMilliseconds;
                    SetRvrStatus(bot, "Waiting in ambush", "Holding the ambush point",
                        $"The next rectangle point is chosen after {AutonomousRvrAmbushAreas.PatrolPauseMilliseconds / 1000} seconds.");
                }
                if (now < _ambushPauseUntil)
                {
                    bot.StopMovingOnPath();
                    bot.StopMoving();
                    // Owner 2026-12-01: during the 45-second pause the ambusher watches the middle of its
                    // rectangle (the gate in the wall). The heading is worked out once per pause; while
                    // the pause lasts it only turns when the current heading differs, so an already
                    // turned bot costs one comparison and no new calculation.
                    if (_ambushFacingPause != _ambushPauseUntil)
                    {
                        _ambushFacingPause = _ambushPauseUntil;
                        _ambushFacingHeading = null;
                        // The destination is the ambush point itself, guaranteed inside the rectangle by the
                        // builder; the bot may stop up to 300 units short of it, outside the end of the area.
                        if (_rvrDestination != null &&
                            AutonomousRvrAmbushAreas.At(_rvrDestination.RegionId, _rvrDestination.X, _rvrDestination.Y) is { } ambushArea)
                            _ambushFacingHeading = bot.GetHeading((int)ambushArea.Gate.X, (int)ambushArea.Gate.Y);
                    }
                    if (_ambushFacingHeading is ushort facing && bot.Heading != facing)
                        bot.TurnTo(facing);
                    return true;
                }
            }
            else
                _ambushPauseUntil = 0;
            if (_rvrDestination == null || _rvrDestination.RegionId == 0 ||
                (!_rvrSharedEvent && now >= _nextRvrPlanReview && !BotSiegeRuntime.Assigned(bot)) ||
                (_rvrIntent == AutonomousRvrEventLayer.Intent.Roam && atDestination))
            {
                // Owner 2026-11-02: only the living leader computes; everyone else waits in formation for the published
                // order instead of picking a frontier of its own.
                // Owner 2026-11-09: a force with no objective (no patrol zone free) is free for sieges and defenses, which reach it as
                // orders; it looked again on every turn (the whole objective list, 3-8 s apart), so it now waits a while.
                if (LeadsRvrParty(bot) && _rvrDestination == null && GameLoop.GameLoopTime < _rvrNoObjectiveUntil)
                {
                }
                else if (LeadsRvrParty(bot))
                {
                    _rvrDestination = ChooseRvrDestination(bot);
                    _ambushPauseUntil = 0;
                    _rvrNoObjectiveUntil = _rvrDestination == null
                        ? GameLoop.GameLoopTime + RvrNoObjectiveWaitMilliseconds + bot.ObjectID % 5_000 : 0;
                    PublishRvrOrder(bot, _rvrDestination);
                    // Owner 2026-11-03: the review is every 90 seconds (it was 45) plus the per-bot spread; with the patrol
                    // point held for twenty-five minutes the review only has to notice an event to join.
                    _nextRvrPlanReview = GameLoop.GameLoopTime + 90_000 + bot.ObjectID % 15_000;
                    _campStartedTick = GameLoop.GameLoopTime;
                    _patrolDestination = null;
                    _rvrApproachDestination = null;
                }
                else if ((_rvrDestination == null || _rvrDestination.RegionId == 0) && _groupDirective?.Leader != null)
                {
                    SetRvrStatus(bot, "Awaiting the leader's order", GoalText(),
                        "Following the party leader until one destination is published for the group");
                    return FollowDynamicGroupLeader(bot, _groupDirective);
                }
                if (_rvrDestination != null)
                    _waitingAtHomeBorderKeep = false;
                if (_rvrDestination == null)
                {
                    // Owner 2026-11-16: a party with no objective (no patrol zone free, no siege, defense or relic to join) goes back to
                    // its home border keep and waits there; its members follow the leader.
                    if (bot.Group != null && LeadsRvrParty(bot))
                    {
                        WaitAtTheHomeBorderKeep(bot);
                        return true;
                    }
                    SetRvrStatus(bot, "Awaiting a frontier objective", "Roam active frontier keeps, relic routes, and enemy forces",
                        "No reachable live enemy force or frontier keep is currently available");
                    return true;
                }
            }

            rally = AutonomousRvrEventLayer.GetRallyOrder(forceId, bot.Realm, GameLoop.GameLoopTime);
            if (rally != null) return HandleSiegeRally(bot, forceId, rally);

            // The ram owns its normal decay after release; the controller never
            // deletes it or mutates the door when the native objective changes.
            ReleaseOwnedSiegeRams(bot);

            GameRelic relic = FindInteractableRelic(bot);
            if (relic != null)
            {
                if (!bot.IsWithinRadius(relic, WorldMgr.INTERACT_DISTANCE))
                    IssuePath(bot, new(relic.X, relic.Y, relic.Z));
                else
                {
                    bot.StopMovingOnPath();
                    bot.StopMoving();
                    bool pickedUp = relic.TryPickup(bot);
                    SetRvrStatus(bot, pickedUp ? "Returning relic" : "Rallying at relic",
                        relic.Name, pickedUp ? "Real relic secured; escorts follow the carrier home" :
                        "Waiting for the required raiders and a free inventory slot");
                }
                return true;
            }

            if (bot.CurrentRegionID != _rvrDestination.RegionId)
            {
                return TravelRvrObjective(bot,_rvrDestination);
            }

            // Owner 2026-11-25: a follower never plans the keep/roam route; it follows its group leader. The keep
            // final post and the initial rendezvous still fall through to their own callers.
            if (dynamicWarband && _groupDirective.Leader != bot && _groupDirective.Leader != null)
            {
                if (AutonomousGroupTravelPolicy.IsKeepDestination(_rvrDestination.Id))
                {
                    if (TryRvrKeepGroupTravel(bot, _rvrDestination, 3_500)) return true;
                }
                else if (TryRvrGroupTravel(bot, _rvrDestination)) return true;
            }
            // Owner 2026-11-26: a party still meeting up (new objective, frontier change, replacement leader) keeps its members
            // behind the leader. The keep/post fallback below is for the leader or for a party already assembled.
            if (dynamicWarband && _groupDirective.Leader != bot && _groupDirective.Leader != null &&
                (AutonomousBotGroupCoordinator.IsAssembling(bot) || AutonomousBotGroupCoordinator.IsInitialMeetup(bot)))
                return FollowDynamicGroupLeader(bot, _groupDirective);

            // Owner 2026-12-08: "l'operatore deve andare a montare le armi d'assedio con tutto il gruppo al seguito". The leader
            // (and the party in formation behind it) goes with its operator to the engine and stays by it; with no operator
            // walking to or working an engine the party goes back to its place in front of the door.
            if (dynamicWarband && _groupDirective.Leader == bot && _rvrSharedEvent &&
                _rvrDestination.Id.StartsWith("rvr-keep-", StringComparison.Ordinal) &&
                AutonomousSiegeJobs.EscortedOperator(bot) is { } engineOperator)
            {
                Vector3 engineSide = new(engineOperator.X, engineOperator.Y, engineOperator.Z);
                if (Vector3.DistanceSquared(new(bot.X, bot.Y, bot.Z), engineSide) > 120 * 120)
                    IssuePath(bot, engineSide, retargetWhileMoving: true);
                else { bot.StopMovingOnPath(); bot.StopMoving(); }
                SetRvrStatus(bot, "Escorting the siege engine", _rvrDestination.MonsterName,
                    $"{engineOperator.Name} sets up and works the engine; the party stays by it");
                return true;
            }
            Vector3 destination = new(_rvrDestination.X, _rvrDestination.Y, _rvrDestination.Z);
            if (IsKeepOrKeepPatrolDestination(_rvrDestination))
            {
                if (FollowKeepTravel(bot, _rvrDestination)) return true;
                destination = _rvrApproachDestination.Value;
            }
            if (Vector2.Distance(new(bot.X, bot.Y), new(destination.X, destination.Y)) > 650)
            {
                // The first outbound leg leaves the safe border keep on foot,
                // keeping the assembled force together through the frontier
                // threshold. Normal faster travel remains available once the
                // force is actually roaming inside the frontier.
                if (IsInFrontier(bot) && TryBeginFasterStableRoute(bot, destination, _rvrDestination.ZoneName))
                    return true;
                IssueVariedRvrPath(bot, destination);
                SetRvrStatus(bot, $"Roaming toward {_rvrDestination.MonsterName}",
                    "Roam active frontier keeps, relic routes, and enemy forces", "Using a collision-safe frontier route", _rvrDestination.MonsterName);
                return true;
            }

            if (_rvrSharedEvent && _rvrDestination.Id.StartsWith("rvr-keep-",StringComparison.Ordinal))
            {
                // A siege is not a random patrol around the gate: a random
                // nearby polygon can be INSIDE the closed enemy keep. Retain
                // the proved approach until real door geometry changes.
                if(Vector3.DistanceSquared(new(bot.X,bot.Y,bot.Z),destination)>120*120)
                    IssuePath(bot,destination);
                else { bot.StopMovingOnPath();bot.StopMoving(); }
                SetRvrStatus(bot,"At keep assault approach",_rvrDestination.MonsterName,
                    "Engaging reachable enemies; advancing through gates only after a real breach");
                return true;
            }
            PatrolRvr(bot);
            // A defense or third-realm patrol stays at its keep until the event ends; only free patrols refresh.
            bool defensePatrol = _rvrSharedEvent && _rvrIntent == AutonomousRvrEventLayer.Intent.DefendEvent &&
                _rvrDestination != null && _rvrDestination.Id.StartsWith("rvr-roam-", StringComparison.Ordinal);
            if (!defensePatrol && GameLoop.GameLoopTime - _campStartedTick > 90_000)
            {
                _rvrDestination = null;
                _rvrApproachDestination = null;
                SetRvrStatus(bot, "Refreshing frontier patrol", "Roam active frontier keeps, relic routes, and enemy forces",
                    "No opposing force arrived at this patrol point; choosing another live objective");
                return true;
            }
            SetRvrStatus(bot, $"Searching near {_rvrDestination.MonsterName}",
                "Roam active frontier keeps, relic routes, and enemy forces", "Scanning for opposing-realm RvR forces", _rvrDestination.MonsterName);
            return true;
        }

        private GameLiving FindRvrTarget(GameBot bot)
        {
            // Player/bot/pet threats are acquired by the bounded early frontier
            // scan, before staging/recovery can consume a turn. Do not repeat
            // that scan here; this late path handles siege objectives only.

            // Doors/lords use the normal GameLiving combat pipeline. There is no
            // direct ownership mutation: if normal server rules reject an NPC
            // attacker (for example, no permitted siege damage), the warband
            // safely continues its live frontier patrol.
            if (_rvrIntent is not (AutonomousRvrEventLayer.Intent.AssaultKeep or AutonomousRvrEventLayer.Intent.AssaultRelicKeep))
                return null; // Roamers still retaliate through normal aggro; they do not initiate an unregistered siege.
            // Any closed door of the target keep keeps its lord off-limits, however far this bot stands from it (the
            // nearby-door check let a bot whose search circle reached the lord but not the inner door attack him).
            bool closedDoor = GameServer.KeepManager.GetKeepsOfRegion(bot.CurrentRegionID)
                .Where(keep => $"rvr-keep-{keep.KeepID}" == _rvrDestination?.Id)
                .Any(keep => keep.Doors.Values.Any(door => ShieldsLord(keep, door)));
            var keepNavigation=AutonomousKeepApproachNavigation.ForRealm(PathfindingProvider.Instance,bot.CurrentRegion,bot.Realm);
            // Staged assault: outer/inner guards first, then the real lord only
            // after a real gate opens.  The lord's normal death pipeline is the
            // only mechanism that can capture/reset a keep.
            GameKeepGuard[] guards = bot.GetNPCsInRadius(TargetSearchRadius)
                .OfType<GameKeepGuard>()
                .Where(guard => guard.IsAlive && guard.Realm != bot.Realm &&
                    (guard.Realm != eRealm.None || BattlegroundBrackets.IsBattlegroundRegion(guard.CurrentRegionID)))
                .Where(guard => guard.Component?.Keep != null && $"rvr-keep-{guard.Component.Keep.KeepID}" == _rvrDestination?.Id)
                .Where(guard => !guard.IsPortalKeepGuard && AutonomousRvrKeepPolicy.IsSiegeObjective(guard.Component?.Keep))
                .Where(guard => !closedDoor || guard is not GuardLord)
                .Where(guard => GameServer.ServerRules.IsAllowedToAttack(bot, guard, true))
                .Where(guard => AutonomousBattlegroundDoors.Applies(bot)
                    ? !AutonomousBattlegroundDoors.BlocksAttack(bot, guard)
                    : PathfindingProvider.Instance.HasLineOfSight(bot.CurrentZone, new(bot.X, bot.Y, bot.Z),
                        new(guard.X, guard.Y, guard.Z), PathfindingProvider.Instance.BlockingDoorAvoidanceFilters))
                .Where(guard => AutonomousRvrDefense.IsRangedDefender(bot) ||
                    AutonomousZoneItinerary.HasCompleteCorridor(keepNavigation, bot.CurrentZone,
                        new(bot.X, bot.Y, bot.Z), new(guard.X, guard.Y, guard.Z)))
                .OrderBy(guard => guard is GuardLord ? 1 : 0)
                .ThenBy(guard => bot.GetDistanceTo(guard))
                .ToArray();
            // Both attacking realms seek the native capture, not an endless
            // guard patrol. Nearby PvP is handled first by the threat scan.
            if (!closedDoor && guards.OfType<GuardLord>().FirstOrDefault() is { } exposedLord &&
                !AutonomousBattlegroundDoors.BlocksAttack(bot, exposedLord)) return exposedLord;
            return SelectDistributedRvrTarget(bot, guards.Cast<GameLiving>().ToArray());
        }

        private bool HandleDungeonArrivalHold(BotBrain brain, GameBot bot, string reason)
        {
            if (AutonomousBotGroupCoordinator.TryGetDungeonInteriorStaging(bot, _groupDirective,
                    out Vector3 staging) && bot.CurrentZone != null &&
                (Vector2.DistanceSquared(new(bot.X, bot.Y), new(staging.X, staging.Y)) > 150 * 150 ||
                 // Owner 2026-11-06: a dungeon has floors; the same spot one floor up or down is not the staging.
                 MathF.Abs(bot.Z - staging.Z) > AutonomousRouteRecoveryPolicy.ArrivalHeightTolerance))
            {
                // MoveAlongGround only clips a straight segment at the first
                // wall. That clipped point is not arrival at an entrance around
                // a corner. Let the normal corridor mover finish the real path.
                IssuePath(bot, staging);
                SetStatus(bot, "Forming inside dungeon entrance", _groupDirective.SharedGoal, reason,
                    _camp?.MonsterName ?? string.Empty, _camp?.ZoneName ?? string.Empty);
                return true;
            }

            bot.StopMovingOnPath();
            bot.StopMoving();
            if (brain.CheckHeals())
                return true;
            bool full = AutonomousRestPolicy.IsFullyRecovered(bot.HealthPercent, bot.ManaPercent,
                bot.EndurancePercent, bot.MaxMana > 0);
            if (full)
            {
                _restingCamp = null;
                bot.WakeRecoveryRest();
            }
            else if (!BotRestRecovery.BlocksRest(bot))
            {
                // Owner 2026-12-06: this hold starts its rest after the generic wake; mark it as
                // the current camp so the existing camp exemption keeps the party seated across turns.
                if (bot.BeginRecoveryRest())
                    _restingCamp = _camp;
            }
            SetStatus(bot, "Forming inside dungeon entrance", _groupDirective.SharedGoal, reason,
                _camp?.MonsterName ?? string.Empty, _camp?.ZoneName ?? string.Empty);
            return true;
        }

        private static GameLiving SelectDistributedRvrTarget(GameBot bot, GameLiving[] candidates)
        {
            if (candidates == null || candidates.Length == 0)
                return null;
            int warbandSize = bot.Group?.GetMembersInTheGroup().OfType<GameBot>().Count() ?? 1;
            long actorKey = bot.DatabaseID > 0 ? bot.DatabaseID : bot.ObjectID;
            // Some attackers focus the objective carrier; the others fight its
            // screen. A human is not preferred merely because it is human.
            if (unchecked((ulong)actorKey) % 3 == 0)
            {
                GameLiving carrier = candidates.FirstOrDefault(GameRelic.IsPlayerCarryingRelic);
                if (carrier != null) return carrier;
            }
            return candidates[AutonomousRvrStaging.TargetIndex(actorKey, candidates.Length, warbandSize)];
        }

        // Owner 2026-12-10: kill-order target pick for the open-field threat scan
        // (RvrTargetPriority, adapted from LivingServer, GPL-3).
        private static GameLiving SelectRvrThreatTarget(GameBot bot, GameLiving[] candidates)
        {
            if (!RvrTargetPriority.RVR_TARGET_PRIORITY_ENABLED)
                return SelectDistributedRvrTarget(bot, candidates);
            if (bot == null || candidates == null || candidates.Length == 0)
                return null;

            int warbandSize = bot.Group?.GetMembersInTheGroup().OfType<GameBot>().Count() ?? 1;
            long actorKey = bot.DatabaseID > 0 ? bot.DatabaseID : bot.ObjectID;
            // Some attackers focus the objective carrier; the others fight its screen.
            if (unchecked((ulong)actorKey) % 3 == 0)
            {
                GameLiving carrier = candidates.FirstOrDefault(GameRelic.IsPlayerCarryingRelic);
                if (carrier != null)
                    return carrier;
            }

            int window = Math.Min(candidates.Length, Math.Max(2, warbandSize));
            return RvrTargetPriority.PickTarget(bot, candidates.Take(window).ToArray());
        }

        private bool TryEngageSharedDungeonOpponent(BotBrain brain, GameBot bot)
        {
            // Shared frontier dungeons use the early bounded threat check;
            // retain this separate path only for the other shared dungeon.
            if (brain == null || bot == null || !AutonomousDungeonPolicy.IsSharedCombatDungeon(bot.CurrentRegionID) ||
                AutonomousDungeonPolicy.IsSharedFrontierDungeon(bot.CurrentRegionID) ||
                brain.HasAggro || bot.InCombat || bot.IsAttacking || IsSafeArea(bot) ||
                !AutonomousBotGroupCoordinator.CanInitiateNewPull(bot))
                return false;

            if (GameLoop.GameLoopTime < _nextSharedDungeonEnemyScan) return false;
            _nextSharedDungeonEnemyScan = GameLoop.GameLoopTime + 1500 + bot.ObjectID % 500;

            IEnumerable<GameLiving> humans = bot.GetPlayersInRadius(TargetSearchRadius)
                .Cast<GameLiving>();
            IEnumerable<GameLiving> worldBots = bot.GetNPCsInRadius(TargetSearchRadius).OfType<GameBot>()
                .Where(candidate => candidate != bot && candidate.IsAutonomousWorldBot && !candidate.IsTemporaryGroupHelper &&
                                    candidate.CurrentRegionID == bot.CurrentRegionID && bot.GetDistanceTo(candidate) <= TargetSearchRadius)
                .Cast<GameLiving>();

            GameLiving opponent = humans.Concat(worldBots)
                .Where(candidate => candidate != null && !IsSafeArea(candidate))
                .Where(candidate => AutonomousFairplay.MayAttackByLevel(bot, candidate)) // fairplay: no grey either way (owner 2026-12-19)
                .Where(candidate => !candidate.IsStealthed && AutonomousDungeonPolicy.CanEngageLocalOpponent(
                    bot.Realm, candidate.Realm, bot.CurrentRegionID, candidate.CurrentRegionID,
                    candidate.IsAlive, GameServer.ServerRules.IsAllowedToAttack(bot, candidate, true)))
                .OrderBy(candidate => bot.GetDistanceTo(candidate))
                .Where(candidate => PathfindingProvider.Instance.HasLineOfSight(bot.CurrentZone,
                    new(bot.X, bot.Y, bot.Z), new(candidate.X, candidate.Y, candidate.Z), PathfindingProvider.Instance.DefaultFilters))
                .FirstOrDefault();
            if (opponent == null)
                return false;

            bot.StopMovingOnPath();
            bot.StopMoving();
            bot.TargetObject = opponent;
            AutonomousBotGroupCoordinator.MarkCombatObserved(bot.Group);
            brain.AddToAggroList(opponent, Math.Max(100, opponent.EffectiveLevel * 12));
            brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
            return true;
        }

        private static GameKeepDoor FindClosedEnemyDoor(GameBot bot, string objectiveId = null) =>
            GameServer.KeepManager.GetKeepsOfRegion(bot.CurrentRegionID)
                .Where(AutonomousRvrKeepPolicy.IsSiegeObjective)
                .Where(keep => keep.Realm != eRealm.None && keep.Realm != bot.Realm)
                .Where(keep => objectiveId == null || objectiveId == $"rvr-keep-{keep.KeepID}")
                // Owner 2026-12-07: a relic keep's doors 7-9 (and the second of 10/11) never block its shrine.
                .SelectMany(keep => keep.Doors.Values.Where(door => RequiredForSiege(keep, door)))
                .Where(door => door.IsAlive && door.IsAttackableDoor && door.State == eDoorState.Closed)
                .Where(door => bot.GetDistanceTo(door) <= TargetSearchRadius)
                .OrderBy(door => bot.GetDistanceTo(door))
                .FirstOrDefault();


        private static GameMerchant FindReachableSiegeMerchant(GameBot bot)
        {
            HashSet<ushort> reachable = ReachableRegions(bot.Realm, bot.CurrentRegionID);
            return WorldMgr.GetAllRegions()
                .Where(region => region != null && reachable.Contains(region.ID))
                .SelectMany(region => region.Merchants)
                .Where(merchant => merchant.ObjectState is GameObject.eObjectState.Active && merchant.CurrentZone != null)
                .Where(merchant => (merchant.Realm == eRealm.None || merchant.Realm == bot.Realm) &&
                                   IsZoneAccessible(bot.Realm, merchant.CurrentZone) &&
                                   merchant.TradeItems != null &&
                                   AutonomousSiegePolicy.IsSiegeMerchant(bot.Realm, merchant.TradeItems.ItemsListID))
                .Where(merchant => merchant.TradeItems.GetAllItems().Values.OfType<DbItemTemplate>()
                    .Any(template => template.Price > 0 && AutonomousSiegePolicy.IsRamKit(bot.Realm, template.Id_nb)))
                .OrderBy(merchant => EstimateTravelMinutes(bot, merchant.CurrentRegionID, merchant.X, merchant.Y))
                .FirstOrDefault();
        }


        private static void ReleaseOwnedSiegeRams(GameBot bot)
        {
            if (bot == null)
                return;
            AutonomousSiegeJobs.Release(bot);
            foreach (GameSiegeWeapon ram in AutonomousSiegeOwnership.All(bot))
                ram.ReleaseControl();
        }


        private GameRelic FindInteractableRelic(GameBot bot) =>
            RelicMgr.GetRelics()
                .Where(relic => relic.ObjectState is GameObject.eObjectState.Active && relic.CurrentRegionID == bot.CurrentRegionID)
                // Owner 2026-12-08: during a relic raid any bot of the raiding realm takes its relic, the first to reach it.
                .Where(relic => RelicRaid.MayPickUp(bot, relic))
                .Where(relic => Distance(bot.X, bot.Y, relic.X, relic.Y) <= 600)
                .Where(relic => !relic.IsMounted || relic.Realm != bot.Realm && RelicMgr.CanPickupRelicFromShrine(bot, relic))
                // A nearby shrine is not reachable through an intact gate.
                // Once breached this is checked again on the next AI turn.
                .Where(relic => !relic.IsMounted || FindClosedEnemyDoor(bot, _rvrDestination?.Id) == null)
                .FirstOrDefault();

        private bool TravelRvrObjective(GameBot bot, CampDestination destination)
        {
            // Owner 2026-11-25: the keep and roam approaches use the single group-travel helper. The other destinations keep
            // the existing battle group logic until their own point of the plan.
            if (AutonomousGroupTravelPolicy.IsKeepDestination(destination.Id))
            {
                if (TryRvrKeepGroupTravel(bot, destination, 3_500)) return true;
            }
            else if (AutonomousGroupTravelPolicy.IsKeepPatrolDestination(destination.Id))
            {
                if (TryRvrGroupTravel(bot, destination)) return true;
            }
            else if (FollowGroupLeaderInBattle(bot, destination, 3_500)) return true;
            else if (HoldGroupLeaderInBattle(bot, destination)) return true;
            if (TryFrontierTransport(bot, destination)) return true;
            if (bot.CurrentRegionID != destination.RegionId)
            {
                // Owner 2026-11-02: "se ad un gruppo viene assegnato un altro compito ... in una frontiera o reame
                // diversi allora il gruppo deve andarci usando OBBLIGATORIAMENTE il portale". No walkable edge joins
                // two frontiers, so a party that cannot board yet holds at the teleporter instead of running a
                // region-crossing search that can only fail and abandon the objective.
                if (AutonomousRvrPatrolRegion.IsPatrolRegion(bot.CurrentRegionID) &&
                    AutonomousRvrPatrolRegion.IsPatrolRegion(destination.RegionId))
                {
                    bot.StopMovingOnPath();
                    bot.StopMoving();
                    SetStatus(bot, "Waiting at the frontier teleporter", _groupDirective?.SharedGoal ?? "Roam the frontier",
                        $"The objective at {destination.MonsterName} is in another frontier; every crossing goes through the teleporter");
                    return true;
                }
                CampDestination previous = _camp;
                _camp = destination;
                try { return TravelAcrossRegions(bot); }
                finally { _camp = previous; }
            }
            if (IsKeepOrKeepPatrolDestination(destination))
            {
                // Owner 2026-11-25: a follower reaches this only at the initial rendezvous or the final post; the
                // leader owns the route. Normal follower travel is handled by the group-travel helper above.
                FollowKeepTravel(bot, destination);
                return true;
            }
            return IssuePath(bot, new(destination.X, destination.Y, destination.Z));
        }

        private bool TryResolveKeepTravelApproach(GameBot bot,CampDestination destination,IPathfindingMgr nav,Vector3 actor,out Vector3 approach)
        {
            approach = default;
            Vector3 center=new(destination.X,destination.Y,destination.Z);
            // Owner 2026-12-12: a raid leg that does not end at a keep goes to the floor on its placeholder's point, not to the keep
            // rings (1,800 first, beyond the 1,500 units that reach a leg). Unreachable, it is logged once and the rings are tried.
            // Owner 2026-12-13: only a leg that says NoKeepApproach (the dragon lair) never falls back to the rings; every other
            // exact leg (the relic raid's fallen relic, an escort) keeps the old fallback.
            if (_raidLegExactPoint != null && destination.Id == _raidLegExactPoint)
            {
                Zone pointZone = bot.CurrentRegion.GetZone(destination.X, destination.Y);
                Vector3? pointFloor = pointZone != null ? nav.GetClosestPoint(pointZone, center, 96, 96, 600, nav.DefaultFilters) : null;
                if (pointFloor.HasValue && RvrKeepRoute.TryBuild(bot.CurrentRegion, nav, bot.Realm, actor, pointFloor.Value, out _))
                {
                    approach = pointFloor.Value;
                    return true;
                }
                if (_raidLegPointLogged != destination.Id)
                {
                    _raidLegPointLogged = destination.Id;
                    string detail = _raidLegNoKeepApproach ? "exact leg, no keep rings" : "trying the keep rings";
                    Log.Warn($"RAID_LEG_POINT_UNREACHABLE bot=\"{bot.Name}\" id={bot.DatabaseID} leg=\"{destination.Id}\" place=\"{destination.MonsterName}\" " +
                             $"region={bot.CurrentRegionID} from={(int)actor.X},{(int)actor.Y},{(int)actor.Z} point={destination.X},{destination.Y},{destination.Z} " +
                             $"floor={(pointFloor.HasValue ? $"{(int)pointFloor.Value.X},{(int)pointFloor.Value.Y},{(int)pointFloor.Value.Z}" : "none")}; {detail}");
                }
                if (_raidLegNoKeepApproach)
                    return false;
            }
            var keep=GameServer.KeepManager.GetKeepsOfRegion(bot.CurrentRegionID)
                .FirstOrDefault(k=>$"rvr-keep-{k.KeepID}"==destination.Id || $"rvr-roam-{k.KeepID}"==destination.Id);
            if(keep!=null && destination.Id.StartsWith("rvr-roam-",StringComparison.Ordinal))
            {
                // The roam anchor is already the exact gate-line post (400
                // inside an own gate, 1,500 beyond an enemy gate). Do not run
                // the ring search around the keep centre: its 800/1,200 rings
                // can fall inside the courtyard (Dun Da Behnn).
                var roamZone=bot.CurrentRegion.GetZone((int)center.X,(int)center.Y);
                Vector3? roamFloor=null;
                if(roamZone!=null) roamFloor=nav.GetClosestPoint(roamZone,center,96,96,600,nav.DefaultFilters);
                if(roamFloor.HasValue){approach=roamFloor.Value;return true;}
                return false;
            }
            if(keep!=null && keep.Realm!=bot.Realm)
            {
                var gateDoors=keep.Doors.Values.Where(d=>ShieldsLord(keep,d)).ToArray();
                var gates=gateDoors.Select(d=>new Vector3(d.X,d.Y,d.Z)).ToArray();
                // Owner 2026-12-05: an inner door is approached from the outer gate side, not
                // through the wall. Caer Sursbrooke's 14078602 otherwise sent the groups to
                // 581491,365109 while the rams worked on the gate side at 582199,365639.
                var approachFrom=gateDoors.GroupBy(d=>new Vector3(d.X,d.Y,d.Z)).ToDictionary(
                    g=>g.Key,
                    g=>InnerDoorApproach(keep,g.First()));
                int lateral = ((int)(bot.DatabaseID % 17) - 8) * 60;
                if(gates.Length>0 && AutonomousRvrApproach.TryGateApproach(nav,bot.CurrentRegion,bot.Realm,actor,center,gates,out approach,lateral,
                    gate=>approachFrom.TryGetValue(gate,out var from)?from:null))return true;
                // With every gate breached, enter on a real connected floor.
                if(gates.Length==0)
                {
                    // Do not stop at the courtyard center while the capturable
                    // lord is upstairs and out of sight. Keep native capture
                    // credit: every attacking realm routes to the same lord.
                    var lord = keep.Guards.Values.OfType<GuardLord>().FirstOrDefault(g => g.IsAlive);
                    if (lord != null) center = new(lord.X, lord.Y, lord.Z);
                    // Owner 2026-12-07: a relic keep has no lord; with its gates open the army goes to the shrine.
                    else if (keep.IsRelic && RelicMgr.GetPadsSnapshot().Where(p => p.CurrentRegionID == keep.Region)
                                 .OrderBy(p => Vector2.DistanceSquared(new(p.X, p.Y), new(keep.X, keep.Y))).FirstOrDefault() is { } shrine)
                        center = new(shrine.X, shrine.Y, shrine.Z);
                    var zone=bot.CurrentRegion.GetZone(destination.X,destination.Y);
                    var floor=nav.GetClosestPoint(zone,center,48,48,256,nav.DefaultFilters);
                    if(floor.HasValue && RvrKeepRoute.TryBuild(bot.CurrentRegion,nav,bot.Realm,actor,floor.Value,out _))
                    { approach=floor.Value;return true; }
                }
            }
            return AutonomousRvrApproach.TryResolveAcrossZones(nav,bot.CurrentRegion,bot.Realm,actor,center,out approach);
        }

        private Vector3? _rvrTravelWaypoint;
        private Vector3 _rvrTravelGoal;
        private bool IssueVariedRvrPath(GameBot bot, Vector3 destination)
        {
            if (!_rvrTravelWaypoint.HasValue || Vector3.DistanceSquared(_rvrTravelGoal, destination) > 500 * 500 ||
                Vector3.DistanceSquared(new(bot.X, bot.Y, bot.Z), _rvrTravelWaypoint.Value) < 180 * 180)
            {
                _rvrTravelGoal = destination;
                _rvrTravelWaypoint = AutonomousRvrTravel.ChooseWaypoint(bot, destination);
            }
            // ChooseWaypoint validates both legs when the final goal is in the
            // same zone. Continue that existing route without a full AI wake.
            // A changed goal or cross-zone route still needs its own planning.
            Vector3? continuation = _rvrTravelGoal == destination && _rvrTravelWaypoint.Value != destination &&
                bot.CurrentZone != null &&
                bot.CurrentRegion.GetZone((int)destination.X, (int)destination.Y) == bot.CurrentZone &&
                bot.CurrentRegion.GetZone((int)_rvrTravelWaypoint.Value.X, (int)_rvrTravelWaypoint.Value.Y) == bot.CurrentZone
                    ? destination : null;
            return IssuePath(bot, _rvrTravelWaypoint.Value, continuation);
        }

        /// <summary>The nearest living party member in this region, or null.</summary>
        private static GameBot NearestLivingMember(GameBot bot) =>
            bot.Group?.GetMembersInTheGroup().OfType<GameBot>()
                .Where(member => member != bot && member.IsAlive && member.CurrentRegionID == bot.CurrentRegionID &&
                    !AutonomousSiegeJobs.IsSiegeOperator(member))
                .OrderBy(member => bot.GetDistanceTo(member))
                .FirstOrDefault();

        /// <summary>
        /// Owner 2026-11-02: a released member waits at its realm's frontier keep for the leader to come for it. This
        /// is that call - the leader's next destination is the keep while it is farther than the pickup radius, and
        /// the whole party follows the leader there. Inside the radius the member walks the last stretch itself
        /// (ReleasedMemberInReach), so the fetch ends before the party drives onto the pad.
        /// </summary>
        /// <param name="waitingOnly">Owner 2026-12-08: before an event army marches only comrades really waiting at the keep are
        /// fetched, not dead ones that have yet to release.</param>
        private bool TryFetchReleasedMember(GameBot bot, out CampDestination fetch, bool waitingOnly = false)
        {
            fetch = null;
            if (bot.Group == null)
                return false;
            foreach (GameBot member in bot.Group.GetMembersInTheGroup().OfType<GameBot>())
            {
                // Owner 2026-11-02: "IsReturningAfterRelease non c'entra con le dinamiche rvr". In an RvR party a comrade is
                // fetched when it waits at the frontier keep, and a dead one always is; that generic return flag has no
                // say here. Earlier it also skipped a living comrade waiting at the keep, which left seven of Gisoenbeth's
                // members piled on the keep point while the leader reported itself formed up twenty-eight thousand units
                // away.
                if (member == bot || member.IsAlive && !member.WaitingAtFrontierKeep || waitingOnly && !member.IsAlive)
                    continue;
                if (!AutonomousFrontierRelease.TryPoint(member.Realm, member.CurrentRegionID,
                        out ushort region, out Point3D keep))
                    continue;
                // Owner 2026-11-24: a living comrade waiting at the keep is fetched where it really
                // stands, not at the keep point. A release can leave it away from the gate (an old
                // path resumed after the teleport), and then the leader kept walking to the gate while
                // the comrade waited 5,400 units away, forever outside the pickup radius. A dead
                // comrade, or one in another region, still uses the keep: that is where it will release.
                bool atMember = member.IsAlive && member.WaitingAtFrontierKeep &&
                                member.ObjectState == GameObject.eObjectState.Active &&
                                member.CurrentRegionID == bot.CurrentRegionID;
                Point3D target = atMember
                    ? new Point3D(member.X, member.Y, member.Z)
                    : keep;
                double distance = region == bot.CurrentRegionID
                    ? Vector3.Distance(new Vector3(bot.X, bot.Y, bot.Z), new Vector3(target.X, target.Y, target.Z))
                    : double.MaxValue;
                if (!AutonomousRvrPickup.LeaderKeepsFetching(distance))
                    continue;
                return SetFetch(bot, member, region, target, keep, atMember, out fetch);
            }
            return false;
        }

        private bool SetFetch(GameBot bot, GameBot member, ushort region, Point3D target, Point3D keep,
            bool atMember, out CampDestination fetch)
        {
            fetch = new CampDestination($"rvr-fetch-{member.DatabaseID}", member.Name,
                atMember ? "its waiting comrade" : "its frontier keep",
                region, target.X, target.Y, target.Z, 1, false, true);
            // Owner 2026-11-04: one line when a fetch begins, not one per AI turn (365 lines for 8 fetches in 50 minutes).
            long now = GameLoop.GameLoopTime;
            if (FetchLogPolicy.ShouldLog(_lastFetchTick, _lastFetchMemberId, now, member.DatabaseID))
            {
                string memberDistance = bot.CurrentRegionID == member.CurrentRegionID
                    ? ((int)bot.GetDistanceTo(member)).ToString()
                    : "other-region";
                Log.Info($"RVR_LEADER_FETCHES_RELEASED_MEMBER member=\"{member.Name}\" region={region} " +
                         $"target={target.X},{target.Y},{target.Z} keep={keep.X},{keep.Y},{keep.Z} " +
                         $"memberDistance={memberDistance} atMember={atMember}");
            }
            _lastFetchTick = now;
            _lastFetchMemberId = member.DatabaseID;
            return true;
        }

        /// <summary>True while this released member may walk to its leader: same region, leader alive, inside the radius.</summary>
        private static bool ReleasedMemberInReach(GameBot bot) =>
            bot.Group?.LivingLeader is GameBot leader && leader != bot && leader.IsAlive &&
            leader.CurrentRegionID == bot.CurrentRegionID &&
            AutonomousRvrPickup.MemberJoinsLeader(bot.GetDistanceTo(leader));

        private static bool IsLivingLeader(GameBot bot) => bot.Group?.LivingLeader == bot && bot.IsAlive;

        /// <summary>
        /// Owner 2026-11-02: "sono partiti uno alla volta". A leader that released at the frontier keep is the last of
        /// its group to fall, so it is the natural rally point: it leaves only once every living comrade is around it
        /// (inside the pickup radius), or once the bounded wait has run out so one unreachable comrade cannot pin the
        /// whole warband to that gate.
        /// </summary>
        private bool ComradesGatheredAtTheKeep(GameBot bot)
        {
            long now = GameLoop.GameLoopTime;
            if (_frontierKeepGatheredSince == 0)
                _frontierKeepGatheredSince = now;

            double farthest = 0;
            Group group = bot.Group;
            if (group != null)
            {
                foreach (GameLiving member in group.GetMembersInTheGroup())
                {
                    if (member == bot)
                        continue;
                    // Owner 2026-11-03: a comrade that is still dead has not reached the keep yet. It used to be skipped, and the
                    // leader left while the last to fall (a release takes 20 to 23 seconds, 90 with a healer) was still on the
                    // ground: hibernia-543043-037 set off for Emain with three of its eight waiting at Druim Ligen.
                    if (!member.IsAlive)
                    {
                        farthest = double.MaxValue;
                        continue;
                    }
                    farthest = member.CurrentRegionID != bot.CurrentRegionID
                        ? double.MaxValue
                        : Math.Max(farthest, bot.GetDistanceTo(member));
                }
            }
            return AutonomousRvrPickup.PartyMayLeaveKeep(farthest, now - _frontierKeepGatheredSince);
        }

        /// <summary>
        /// Owner 2026-11-02: "La scelta la fa il capo. Solo lui calcola la destinazione. e i componenti del gruppo la
        /// ereditano." True only for the living leader of its party (a bot with no party leads itself). Every member
        /// computes nothing: it follows the party leader until one complete order is published.
        /// </summary>
        private static bool LeadsRvrParty(GameBot bot) =>
            MayComputeRvrDestination(bot?.Group != null, bot?.Group?.LivingLeader == bot);

        /// <summary>Owner 2026-11-02: "La scelta la fa il capo... i componenti del gruppo la ereditano". Kept separate so
        /// the rule is testable: a bot with no party leads itself, a party member never computes.</summary>
        public static bool MayComputeRvrDestination(bool hasParty, bool isLivingLeader) => !hasParty || isLivingLeader;

        /// <summary>
        /// Owner 2026-11-02: "nessuno deve ricevere una destinazione prima che 6 7 e 8 siano complete". Called only after
        /// the leader has finished the whole chain - candidate list, event-layer plan, choice and frontier pin - so the
        /// party sees target and region in one write. PublishCamp itself refuses any caller that is not the party's living
        /// leader, and refuses while the party is still assembling or regrouping.
        /// </summary>
        private static void PublishRvrOrder(GameBot bot, CampDestination chosen)
        {
            if (bot?.Group == null || chosen == null)
                return;
            AutonomousBotGroupCoordinator.PublishCamp(bot, new AutonomousBotGroupCoordinator.SharedCamp(
                chosen.Id, chosen.MonsterName, chosen.ZoneName, chosen.RegionId, chosen.X, chosen.Y, chosen.Z,
                chosen.IsDungeon, chosen.IsFrontier, chosen.TargetLevel));
        }

        private CampDestination ChooseRvrDestination(GameBot bot)
        {
            // Owner 2026-11-02: the coordinator assigns the frontier - "pattuglia in una delle tre zone di frontiera tra
            // emain odin e hadrian ... il sistema gli assegna la zona" - so the leader's candidate list is gathered over
            // all three frontiers, not only the one the party stands in. Which of the three is patrolled is decided by
            // AutonomousRvrRoamZones inside the event layer; the assigned region is written back from the chosen plan.
            // Travel between frontiers stays by the teleporter, never on foot.
            HashSet<ushort> reachable = [.. AutonomousRvrRoamZones.PatrolOrder.Where(AutonomousRvrPatrolRegion.IsPatrolRegion)];
            // Owner 2026-11-02: "ovviamente se qualcuno ha fatto release il leader lo va a prendere", "con tutto il
            // gruppo rimasto al seguito". The keep where the member waits becomes the next destination, and the rest
            // of the party marches behind the leader until the member can walk the last stretch itself.
            if (TryFetchReleasedMember(bot, out CampDestination fetch))
                return fetch;
            // Owner 2026-11-25: a stealth class on its own patrols the ambush rectangle it is assigned (AutonomousRvrAmbushAreas), not a
            // frontier zone, and joins no siege, defense or hunt.
            if (bot.Group == null && AutonomousRvrFormation.IsAmbusher(false, (eCharacterClass)bot.CharacterClass.ID))
                return ChooseAmbushDestination(bot);
            HashSet<ushort> local = reachable;
            var choices = new List<CampDestination>();
            var objectives = new List<AutonomousRvrEventLayer.LiveObjective>();
            RvrPlanningView planning = GetRvrPlanningView();
            // Owner 2026-11-02: hunting an opposing party is no longer a choice - "bisogna cambiare... sicuramente la 3",
            // where 3 was "the group only knows enemies that are attacking a keep, carrying a relic or fighting it". The
            // enemy positions used to be listed here straight from the bot registry, with no sight range at all; that is
            // gone, so a group meets enemies inside an event, never because it can read their coordinates.
            // planning.Count(region, realm) below still supplies the head-count the event caps need.

            // Relic ownership remains wholly native. A player or bot carrier
            // is merely a live three-realm event anchor: allies escort, while
            // both other realms can contest the carrier under per-realm caps.
            foreach (GameRelic relic in RelicMgr.GetRelics())
            {
                GameLiving carrier = relic?.CurrentCarrier;
                if (carrier == null && !relic.IsMounted && relic.ObjectState == GameObject.eObjectState.Active &&
                    reachable.Contains(relic.CurrentRegionID))
                {
                    string groundId = RelicObjectiveId(relic);
                    choices.Add(new(groundId, $"dropped {relic.Name}", relic.CurrentZone?.Description ?? "frontier",
                        relic.CurrentRegionID, relic.X, relic.Y, relic.Z, 1, false, true));
                    objectives.Add(new(groundId, $"dropped {relic.Name}", AutonomousRvrEventLayer.Intent.HuntEnemy,
                        relic.OriginalRealm, relic.CurrentRegionID, relic.X, relic.Y, relic.Z, false, 1, 0, 0, 0, true));
                    continue;
                }
                if (carrier == null || !carrier.IsAlive || !reachable.Contains(carrier.CurrentRegionID) || !IsInRvrFrontier(carrier))
                    continue;
                string id = RelicObjectiveId(relic);
                CampDestination destination = new(id, $"active {relic.Name}",
                    carrier.CurrentZone?.Description ?? "frontier", carrier.CurrentRegionID, carrier.X, carrier.Y, carrier.Z, 1, false, true);
                choices.Add(destination);
                objectives.Add(new(id, destination.MonsterName, AutonomousRvrEventLayer.Intent.HuntEnemy, carrier.Realm,
                    carrier.CurrentRegionID, carrier.X, carrier.Y, carrier.Z, false, 1, 0, 0, 0, true));
            }

            // Owner 2026-11-09: the patrol zone of this force, and the keeps of that zone offered as patrol anchors only when a complete
            // route to them is known from the zone the bot stands in (checked a few milliseconds at a time, AutonomousRvrPatrolPoints.Pump).
            AutonomousRvrRoamZones.PatrolZone? ownZone = AutonomousRvrRoamZones.PatrolZoneFor(
                _groupDirective?.GroupId ?? $"rvr-{bot.DatabaseID}", bot.Realm, GameLoop.GameLoopTime);
            AutonomousRvrPatrolPoints.Pump(PathfindingProvider.Instance, GameLoop.GameLoopTime);
            bool AnchorUsable(AbstractGameKeep keep, int kind, Vector3 goal)
            {
                if (!ownZone.HasValue || bot.CurrentRegionID != keep.Region || bot.CurrentZone == null ||
                    ownZone.Value.Region != keep.Region || keep.CurrentRegion?.GetZone(keep.X, keep.Y)?.ID != ownZone.Value.Zone)
                    return true; // not an anchor of this force's patrol zone, or in another region: nothing to check
                // The route cache key does not contain the goal: separate the
                // own post (400 outside) from the enemy post (1,500 outside).
                int anchorKey = keep.KeepID * 4 + kind * 2 + (keep.Realm == bot.Realm ? 1 : 0);
                return AutonomousRvrPatrolPoints.AnchorReachable(bot.CurrentRegion, bot.Realm, bot.CurrentZone.ID,
                    new(bot.X, bot.Y, bot.Z), ownZone.Value.Zone, anchorKey, goal, GameLoop.GameLoopTime);
            }
            // Keep/relic locations are live server objectives, not synthesized
            // camps. All legal reachable frontier keeps get equal selection weight.
            foreach (Region region in WorldMgr.GetAllRegions().Where(region => region != null && local.Contains(region.ID)))
            {
                foreach (AbstractGameKeep keep in GameServer.KeepManager.GetKeepsOfRegion(region.ID)
                             .Where(keep => AutonomousRvrKeepPolicy.IsSiegeObjective(keep) && IsFrontierRegionPoint(keep.Region, keep.X, keep.Y)))
                {
                    string id = $"rvr-keep-{keep.KeepID}";
                    string label = keep.IsRelic ? $"relic keep {keep.Name}" : $"keep {keep.Name}";
                    CampDestination destination = new(id, label, keep.Name, keep.Region, keep.X, keep.Y, keep.Z, 1, false, true);
                    choices.Add(destination);
                    int closedDoors = keep.Doors.Values.Count(door => door.IsAlive && door.State == eDoorState.Closed);
                    int guards = keep.Guards.Values.Count(guard => guard.IsAlive);
                    if (keep.Realm != bot.Realm || AnchorUsable(keep, 0, new(keep.X, keep.Y, keep.Z)))
                    objectives.Add(new(id, label,
                        keep.Realm == bot.Realm ? AutonomousRvrEventLayer.Intent.Roam :
                        keep.IsRelic ? AutonomousRvrEventLayer.Intent.AssaultRelicKeep : AutonomousRvrEventLayer.Intent.AssaultKeep,
                        keep.Realm, keep.Region, keep.X, keep.Y, keep.Z, keep.IsRelic,
                        planning.Count(keep.Region, bot.Realm).Enemies,
                        planning.Count(keep.Region, bot.Realm).Allies,
                        guards, closedDoors, UnderAttack:
                        keep.LastAttackedByEnemyTick > 0 && keep.CurrentRegion.Time - keep.LastAttackedByEnemyTick < 120_000 ||
                        keep.Guards.Values.Any(guard => guard.IsAlive && guard.InCombat)));
                    // Every live frontier keep also supplies a patrol anchor;
                    // small warbands can roam there without declaring a siege.
                    // A roam anchor is never the keep's database centre: an
                    // enemy keep is 1,500 units beyond its outer attackable
                    // gate, an own keep 400 units outside it, both on the
                    // centre->gate line (Dun Da Behnn's centre is the inner
                    // keep, inside the courtyard).
                    string roamId = $"rvr-roam-{keep.KeepID}";
                    int roamX = keep.X, roamY = keep.Y, roamZ = keep.Z;
                    bool ownKeep = keep.Realm == bot.Realm;
                    Vector3 roamPost = default;
                    if (ownKeep)
                    {
                        if (!AutonomousRvrApproach.TryOwnRoamPost(keep, out roamPost))
                            continue; // no walkable point just outside the gate: do not offer this anchor
                    }
                    else if (!AutonomousRvrApproach.TryRoamStandoff(keep, out roamPost))
                        continue; // no proved exterior point: do not offer the enemy keep at all
                    roamX = (int)roamPost.X; roamY = (int)roamPost.Y; roamZ = (int)roamPost.Z;
                    if (!AnchorUsable(keep, 1, new(roamX, roamY, roamZ))) continue;
                    if (_loggedRoamAnchors.TryAdd((keep.KeepID, ownKeep), 0))
                        Log.Info($"RVR_ROAM_ANCHOR keep=\"{keep.Name}\" id={keep.KeepID} side={(ownKeep ? "own" : "enemy")} center={keep.X},{keep.Y},{keep.Z} anchor={roamX},{roamY},{roamZ}");
                    choices.Add(new(roamId, $"frontier near {keep.Name}", keep.Name, keep.Region, roamX, roamY, roamZ, 1, false, true));
                    objectives.Add(new(roamId, $"frontier near {keep.Name}", AutonomousRvrEventLayer.Intent.Roam,
                        keep.Realm, keep.Region, roamX, roamY, roamZ, keep.IsRelic, 0, 0, guards, closedDoors));
                }
            }

            // Roaming is not limited to the road between keeps: each frontier zone has fixed patrol points. This does not
            // query the database or create PvE goals. Combat remains normal RvR/nearby self-defense.
            var patrolNav = PathfindingProvider.Instance;
            if (patrolNav.IsAvailable)
            {
                // Owner 2026-11-08: every frontier zone has its own twelve fixed patrol points, spread over the zone
                // (AutonomousRvrPatrolPoints); the live clearings only seed their candidates.
                var patrolZones = AutonomousRvrRoamZones.AllZones.Where(z => local.Contains(z.Region)).ToArray();
                AutonomousRvrPatrolPoints.BuildSome(patrolZones,
                    () => [.. CampCatalogSnapshot().Where(c => c.IsFrontier && !c.IsDungeon && c.LiveMobCount > 0 && c.Zone != null)
                        .Select(c => (c.RegionId, c.Zone.ID, new Vector3(c.X, c.Y, c.Z)))], GameLoop.GameLoopTime);
                // Owner 2026-11-09: only the points of the force's own zone that the bot has a complete route to from where it stands
                // (in another region the group crosses by the teleporter, so nothing is checked there).
                foreach (AutonomousRvrRoamZones.PatrolZone patrolZone in patrolZones.Where(z => ownZone.HasValue && z == ownZone.Value))
                {
                    string zoneName = WorldMgr.GetRegion(patrolZone.Region)?.Zones.FirstOrDefault(z => z.ID == patrolZone.Zone)?.Description ?? "frontier";
                    // The route checks are queued and done a few milliseconds at a time (AutonomousRvrPatrolPoints.Pump).
                    List<(int Index, Vector3 Point)> points = bot.CurrentRegionID == patrolZone.Region && bot.CurrentZone != null
                        ? AutonomousRvrPatrolPoints.ReachablePoints(bot.CurrentRegion, bot.Realm, bot.CurrentZone.ID, patrolZone.Zone,
                            new(bot.X, bot.Y, bot.Z), GameLoop.GameLoopTime)
                        : [.. AutonomousRvrPatrolPoints.PointsOf(patrolZone.Region, patrolZone.Zone).Select((p, i) => (i, p))];
                    foreach ((int index, Vector3 point) in points)
                    {
                        string id = $"rvr-camp-patrol-{patrolZone.Region}-{patrolZone.Zone}-{index}";
                        string name = $"frontier patrol in {zoneName}";
                        int x = (int)point.X, y = (int)point.Y, z = (int)point.Z;
                        choices.Add(new(id, name, zoneName, patrolZone.Region, x, y, z, 1, false, true));
                        objectives.Add(new(id, name, AutonomousRvrEventLayer.Intent.Roam, eRealm.None, patrolZone.Region,
                            x, y, z, false, 0, 0, 0, 0));
                    }
                }
            }

            return PlanRvr(bot, choices, objectives);
        }

        /// <summary>
        /// Owner 2026-11-25: where a stealth class on its own goes: random walkable points of its ambush rectangle (both halves of the wall),
        /// the ones it has a complete route to from where it stands (checked off the AI turn, AutonomousRvrPatrolPoints). The rectangle is
        /// built over a few reviews, one at a time; until its points exist the bot has no destination and asks again.
        /// </summary>
        private CampDestination ChooseAmbushDestination(GameBot bot)
        {
            long now = GameLoop.GameLoopTime;
            AutonomousRvrAmbushAreas.Area area = AutonomousRvrAmbushAreas.AssignFor(bot.DatabaseID, bot.Realm, now);
            AutonomousRvrPatrolPoints.Pump(PathfindingProvider.Instance, now);
            // The rectangle this bot needs is built first; the others over the next calls.
            AutonomousRvrPatrolPoints.BuildAmbushSome(AutonomousRvrAmbushAreas.All.OrderBy(other => other.Index == area.Index ? 0 : 1), now);
            bool insideArea = bot.CurrentRegionID == area.Region && area.Contains(bot.X, bot.Y);
            if (!insideArea)
            {
                // Owner 2026-11-26: from outside the rectangle, ask for one entry point only. Checking all 24 points from the
                // keep or the road costs 24 long pathfinding queries and leaves the solo bot waiting on the route worker.
                Vector3 entry = AutonomousRvrPatrolPoints.EntryPoint(area.Region, area.PointsZone) ?? area.Gate;
                if (DiagnosticLog.Allow($"ambush-entry:{bot.DatabaseID}", now, 10 * 60_000, out int entrySuppressed))
                    Log.Info($"RVR_AMBUSH_ENTRY bot=\"{bot.Name}\" id={bot.DatabaseID} area=\"{area.Name}\" index={area.Index} " +
                             $"region={area.Region} at={(int)entry.X},{(int)entry.Y},{(int)entry.Z}" +
                             LogRateLimiter.SuppressedSuffix(entrySuppressed));
                _rvrSharedEvent = false;
                _rvrIntent = AutonomousRvrEventLayer.Intent.Roam;
                return new CampDestination("rvr-ambush-entry", $"ambush entry, {area.Name}", area.Name, area.Region,
                    (int)entry.X, (int)entry.Y, (int)entry.Z, 1, false, true);
            }
            Vector3[] areaPoints = AutonomousRvrPatrolPoints.PointsOf(area.Region, area.PointsZone);
            int totalPoints = areaPoints.Length;
            if (totalPoints == 0)
                return null;
            // Owner 2026-11-26: one candidate at a time. The first point with no answer yet asks the worker and ends this turn;
            // a cached failure is skipped at once. Checking all 24 from the same cell is what left the solo bots waiting.
            Vector2 here = new(bot.X, bot.Y);
            List<int> candidates = CandidatePoints(areaPoints, here, minimumSpacing: true);
            if (candidates.Count == 0)
                candidates = CandidatePoints(areaPoints, here, minimumSpacing: false);
            if (candidates.Count == 0)
                candidates = Enumerable.Range(0, totalPoints).ToList();
            int tried = 0;
            int pendingCandidate = -1;
            foreach (int index in candidates)
            {
                AutonomousRvrPatrolPoints.RouteState state = AutonomousRvrPatrolPoints.GetRouteState(
                    bot.CurrentRegion, bot.Realm, bot.CurrentZone?.ID ?? 0, area.PointsZone, index,
                    new(bot.X, bot.Y, bot.Z), now);
                if (state == AutonomousRvrPatrolPoints.RouteState.Reachable)
                {
                    _rvrSharedEvent = false;
                    _rvrIntent = AutonomousRvrEventLayer.Intent.Roam;
                    return AmbushPoint(area, index, areaPoints[index]);
                }
                if (state == AutonomousRvrPatrolPoints.RouteState.Unknown)
                {
                    pendingCandidate = index;
                    break;
                }
                tried++;
            }
            if (pendingCandidate >= 0)
            {
                if (DiagnosticLog.Allow($"ambush-pending:{bot.DatabaseID}", now, 10 * 60_000, out int pendingSuppressed))
                    Log.Info($"RVR_AMBUSH_PENDING bot=\"{bot.Name}\" id={bot.DatabaseID} area=\"{area.Name}\" index={area.Index} " +
                             $"candidate={pendingCandidate} tried={tried} total={totalPoints} zone={bot.CurrentZone?.ID} " +
                             $"at={(int)bot.X},{(int)bot.Y},{(int)bot.Z}" + LogRateLimiter.SuppressedSuffix(pendingSuppressed));
                return null;
            }
            if (DiagnosticLog.Allow($"ambush-no-route:{bot.DatabaseID}", now, 10 * 60_000, out int suppressed))
                Log.Info($"RVR_AMBUSH_NO_ROUTE bot=\"{bot.Name}\" id={bot.DatabaseID} area=\"{area.Name}\" index={area.Index} " +
                         $"tried={tried} total={totalPoints} zone={bot.CurrentZone?.ID} " +
                         $"at={(int)bot.X},{(int)bot.Y},{(int)bot.Z}" + LogRateLimiter.SuppressedSuffix(suppressed));
            if (AutonomousRvrStaging.TryGetBorderKeepHere(bot, out AutonomousRvrStaging.BorderKeep keep) &&
                TryResolveRvrBorderStaging(keep, out Vector3 staging, bot.DatabaseID, AutonomousRvrLogin.Pad(bot.Realm)))
            {
                // Owner 2026-11-26: a solo ambusher inside its rectangle with every candidate known unreachable from here has no
                // leader to pull it out. Walk it back to the validated staging floor of the border keep; from there the next
                // review retries the rectangle. The travelling case is handled by the single entry point above.
                if (DiagnosticLog.Allow($"ambush-stage:{bot.DatabaseID}", now, 10 * 60_000, out int stageSuppressed))
                    Log.Info($"RVR_AMBUSH_STAGING_FALLBACK bot=\"{bot.Name}\" id={bot.DatabaseID} area=\"{area.Name}\" " +
                             $"keep=\"{keep.Name}\" at={(int)staging.X},{(int)staging.Y},{(int)staging.Z}" +
                             LogRateLimiter.SuppressedSuffix(stageSuppressed));
                _rvrSharedEvent = false;
                _rvrIntent = AutonomousRvrEventLayer.Intent.Roam;
                return new CampDestination("rvr-ambush-stage", keep.Name, keep.Name, keep.RegionId,
                    (int)staging.X, (int)staging.Y, (int)staging.Z, 1, false, true);
            }
            return null;
        }

        /// <summary>Ambush points on either side of the wall, in random order; with <paramref name="minimumSpacing"/> they
        /// keep the patrol's 2,500-unit gap from where the bot stands. The route check decides whether the wall can be crossed.</summary>
        private static List<int> CandidatePoints(Vector3[] points, Vector2 here, bool minimumSpacing) =>
            Enumerable.Range(0, points.Length)
                .Where(index => !minimumSpacing ||
                                Vector2.Distance(here, new(points[index].X, points[index].Y)) >=
                                AutonomousRvrAmbushAreas.MinimumPointSpacing)
                // Owner 2026-11-26: random, not nearest first: nearest first made a solo ambusher bounce A-B-A-B between the
                // same two points while still satisfying the 2,500-unit gap.
                .OrderBy(_ => Random.Shared.Next())
                .ToList();

        private static CampDestination AmbushPoint(AutonomousRvrAmbushAreas.Area area, int index, Vector3 point) =>
            new($"{AutonomousRvrAmbushAreas.PointIdPrefix}{area.Index}-{index}", $"ambush area, {area.Name}", area.Name,
                area.Region, (int)point.X, (int)point.Y, (int)point.Z, 1, false, true);

        /// <summary>The leader's choice from the candidates and objectives it gathered: the event layer's plan, written back to the leader.</summary>
        private CampDestination PlanRvr(GameBot bot, List<CampDestination> choices, List<AutonomousRvrEventLayer.LiveObjective> objectives)
        {
            if (choices.Count == 0)
                return null;

            GameBot[] warband = bot.Group?.GetMembersInTheGroup().OfType<GameBot>()
                .Where(member => member.IsAutonomousWorldBot && AutonomousObjectiveAssignments.Is(member, eAutonomousObjectiveKind.RvR))
                .ToArray() ?? [];
            if (warband.Length == 0)
                warband = [bot];
            int averageLevel = (int)Math.Round(warband.Average(member => member.Level));
            int healers = warband.Count(member => member.ClassName.Contains("cleric", StringComparison.OrdinalIgnoreCase) ||
                                                    member.ClassName.Contains("healer", StringComparison.OrdinalIgnoreCase) ||
                                                    member.ClassName.Contains("druid", StringComparison.OrdinalIgnoreCase) ||
                                                    member.ClassName.Contains("bard", StringComparison.OrdinalIgnoreCase));
            bool siegeReady = warband.Length >= 4 && averageLevel >= 35 && CanSupplySiege(bot);
            // Owner 2026-10-31 (step 5 of the RvR plan): a stealth class on its own (not the Minstrel, who gives the group the
            // priority) is an ambusher: it keeps to the roaming reserve, patrolling its ambush rectangle (owner 2026-11-25, see
            // ChooseAmbushDestination) and striking from stealth, and does not go to sieges, defenses or hunts (the brain's
            // BotRvrAmbush does the striking). Owner 2026-12-01: no fixed 30% group reserve any more; only ambushers stay out.
            bool ambusher = bot.Group == null && AutonomousRvrFormation.IsAmbusher(false, (eCharacterClass)bot.CharacterClass.ID);
            AutonomousRvrEventLayer.Plan plan = AutonomousRvrEventLayer.ChooseOrJoin(
                new AutonomousRvrEventLayer.Force(_groupDirective?.GroupId ?? $"rvr-{bot.DatabaseID}", bot.Realm,
                    warband.Length, averageLevel, healers, siegeReady, ambusher,
                    warband.Select(member => member.DatabaseID).ToArray(), warband.Min(member => member.Level)),
                objectives, GameLoop.GameLoopTime, Random.Shared.NextDouble(),
                new AutonomousRvrEventLayer.PatrolPosition(bot.CurrentRegionID, (int)bot.X, (int)bot.Y));
            _rvrSharedEvent = plan?.IsSharedEvent == true;
            _rvrIntent = plan?.Intent ?? AutonomousRvrEventLayer.Intent.Roam;
            bot.TempProperties.SetProperty("RvrWarbandIntent", (int)_rvrIntent);
            CampDestination chosen = choices.FirstOrDefault(destination => destination.Id == plan?.TargetId) ??
                (plan == null ? null : new CampDestination(plan.TargetId, plan.Name, plan.Name,
                    plan.RegionId, plan.X, plan.Y, plan.Z, 1, false, true));
            // Owner 2026-11-02: the assigned frontier lasts as long as the task; a new patrol in another frontier is
            // a new objective, and only then may the region change - and the party crosses to it through the
            // teleporter (TravelRvrObjective never walks between two frontiers).
            if (chosen != null && AutonomousRvrPatrolRegion.IsPatrolRegion(chosen.RegionId))
                _rvrFrontierRegion = chosen.RegionId;
            return chosen;
        }

        /// <summary>The frontier the current patrol is assigned to; see AutonomousRvrPatrolRegion.</summary>
        private ushort _rvrFrontierRegion;

        /// <summary>A leader whose search found no objective looks again after this long (plus a spread of its own).</summary>
        public const long RvrNoObjectiveWaitMilliseconds = 20_000;

        private long _rvrNoObjectiveUntil;

        private AutonomousRvrEventLayer.Intent _rvrIntent;
        private long _nextRvrPlanReview;
        private long _ambushPauseUntil;
        private long _ambushFacingPause;
        private ushort? _ambushFacingHeading;
        // Removed world objects have ObjectID zero. Realm/type remains unique
        // while two or more relics are simultaneously carried or dropped.
        private static string RelicObjectiveId(GameRelic relic) =>
            AutonomousRvrEventLayer.RelicCarrierTargetId(relic);

        private void PatrolRvr(GameBot bot)
        {
            if (_rvrDestination == null)
                return;
            Vector3 current = new(bot.X, bot.Y, bot.Z);
            if (!_patrolDestination.HasValue || Vector3.DistanceSquared(current, _patrolDestination.Value) < 120 * 120)
            {
                Zone zone = bot.CurrentZone;
                Vector3 center = _rvrApproachDestination ?? new(_rvrDestination.X, _rvrDestination.Y, _rvrDestination.Z);
                // An ambush rectangle point is reached exactly: a random 700-unit point around it would keep the bot outside
                // the 300-unit arrival radius and it would circle the point instead of stopping on it.
                if (_rvrDestination != null && AutonomousRvrAmbushAreas.IsAmbushPoint(_rvrDestination.Id))
                    _patrolDestination = center;
                else
                    _patrolDestination = PathfindingProvider.Instance.GetRandomPoint(zone, center, 700,
                        PathfindingProvider.Instance.DefaultFilters) ?? center;
                if(IsKeepOrKeepPatrolDestination(_rvrDestination) &&
                    !AutonomousZoneItinerary.HasCompleteCorridor(AutonomousKeepApproachNavigation.ForRealm(PathfindingProvider.Instance,bot.CurrentRegion,bot.Realm),zone,current,_patrolDestination.Value))
                    _patrolDestination=center;
                _nextMoveOrderTick = 0;
            }
            IssuePath(bot, _patrolDestination.Value);
        }

        private void SetRvrStatus(GameBot bot, string activity, string progress, string detail, string target = "", string destination = null)
        {
            if (bot.PersistentRecord != null)
                bot.PersistentRecord.ObjectivePhase = activity;
            // Owner 2026-11-01: the destination column said where the plan will end (the patrol zone) while the activity said the bot was
            // travelling to its border keep. Staging passes the keep it is really heading for.
            SetStatus(bot, activity, "Active frontier RvR", detail, target, destination ?? _rvrDestination?.ZoneName ?? string.Empty, true);
        }

        private void BeginSavageMeleePull(GameBot bot, GameNPC target)
        {
            long nowTick = GameLoop.GameLoopTime;
            _savageMeleePullTarget = target;
            _savageMeleePullCampId = _camp?.Id ?? string.Empty;
            _savageMeleePullAssignmentId = bot.PersistentRecord?.ObjectiveAssignmentId ?? string.Empty;
            _savageMeleePullGroup = bot.Group;
            _savageMeleePullLastPosition = new(bot.X, bot.Y, bot.Z);
            _savageMeleePullLastDistance = (int)bot.GetDistanceTo(target);
            _savageMeleePullTargetHealth = target.Health;
            _savageMeleePullLastAttackTick = bot.LastAttackTick;
            _savageMeleePullLastAttackedTick = bot.LastAttackedByEnemyTick;
            _savageMeleePullStartedTick = nowTick;
            _savageMeleePullProgressTick = nowTick;
            _savageMeleePullRetried = false;
            bot.WakeRecoveryRest();
        }

        // A cast handler still attached well past its cast time freezes the bot:
        // the follow tick stops a casting NPC, and the brain waits for the active
        // cast before choosing anything else. Clear it once it is clearly stale.
        private void ClearStaleCast(GameBot bot)
        {
            object handler = bot.castingComponent?.SpellHandler;
            long nowTick = GameLoop.GameLoopTime;
            if (handler == null)
            {
                _pullWatchCastHandler = null;
                return;
            }
            if (!ReferenceEquals(handler, _pullWatchCastHandler))
            {
                _pullWatchCastHandler = handler;
                _pullWatchCastSinceTick = nowTick;
                return;
            }
            if (SavageBotCombatPolicy.IsStaleCast(bot.castingComponent.SpellHandler.Spell, _pullWatchCastSinceTick, nowTick))
            {
                bot.StopCurrentSpellcast();
                _pullWatchCastHandler = null;
            }
        }

        private void ClearSavageMeleePull()
        {
            _savageMeleePullTarget = null;
            _savageMeleePullCampId = string.Empty;
            _savageMeleePullAssignmentId = string.Empty;
            _savageMeleePullGroup = null;
            _savageMeleePullRetried = false;
        }

        // A follower can see a corridor blocker before its designated puller.
        // The follower publishes only a one-shot target; the puller's own Tick
        // starts and owns the recovery clock. Repeated reports never reset it.
        internal static void QueueSavageMeleePullHandoff(GameBot puller, GameNPC target)
        {
            if (puller?.CharacterClass != null && target != null &&
                SavageBotCombatPolicy.MustMeleePull((eCharacterClass)puller.CharacterClass.ID))
                puller.TempProperties.SetProperty(PendingSavageMeleePullHandoffKey,
                    new PendingSavageMeleePullHandoff(target, puller.Group,
                        puller.PersistentRecord?.ObjectiveAssignmentId ?? string.Empty,
                        puller.LastAttackTick, puller.LastAttackedByEnemyTick, target.Health));
        }

        internal static bool IsSavageMeleePullHandoffCoolingDown(GameBot puller, GameNPC target)
        {
            if (puller == null || target == null)
                return false;
            var failure = puller.TempProperties.GetProperty<FailedSavageMeleePullHandoff>(
                FailedSavageMeleePullHandoffKey);
            return failure.TargetId == target.ObjectID && failure.RegionId == target.CurrentRegionID &&
                failure.Group == puller.Group &&
                string.Equals(failure.AssignmentId,
                    puller.PersistentRecord?.ObjectiveAssignmentId ?? string.Empty, StringComparison.Ordinal) &&
                GameLoop.GameLoopTime < failure.RetryAfterTick;
        }

        private void AcceptSavageMeleePullHandoff(BotBrain brain, GameBot bot)
        {
            if (!bot.TempProperties.TryRemoveProperty(PendingSavageMeleePullHandoffKey, out object value) ||
                value is not PendingSavageMeleePullHandoff pending ||
                pending.Group == null || pending.Group != bot.Group ||
                !string.Equals(pending.AssignmentId,
                    bot.PersistentRecord?.ObjectiveAssignmentId ?? string.Empty, StringComparison.Ordinal))
                return;

            GameNPC target = pending.Target;
            if (target == null ||
                !SavageBotCombatPolicy.MustMeleePull((eCharacterClass)bot.CharacterClass.ID) ||
                _savageMeleePullTarget == target || target.IsAlive != true ||
                target.CurrentRegion != bot.CurrentRegion || bot.TargetObject != target ||
                brain.GetBaseAggroAmount(target) <= 0 ||
                SavageBotCombatPolicy.HasMeleePullContact(pending.AttackTick, bot.LastAttackTick,
                    pending.AttackedTick, bot.LastAttackedByEnemyTick, pending.TargetHealth,
                    target.Health))
                return;

            if (IsSavageMeleePullHandoffCoolingDown(bot, target))
            {
                ReleaseSavageMeleePullTarget(brain, bot, target);
                return;
            }
            BeginSavageMeleePull(bot, target);
        }

        // Consecutive pulls at the current camp that never reached or hit their
        // target. Failed targets are only skipped for 90 s, so a camp whose spawns
        // are all unreachable (bear cubs across water, corpse flickers on a ledge)
        // used to hold a solo bot standing still for over an hour.
        internal const int UnreachablePullsBeforeCampAbandon = 3;
        private int _campPullFailures;
        private string _campPullFailureCampId = string.Empty;

        private bool AbandonCampAfterUnreachablePulls(GameBot bot)
        {
            if (_camp == null || bot.Group != null)
                return false;
            if (!string.Equals(_campPullFailureCampId, _camp.Id, StringComparison.Ordinal))
            {
                _campPullFailureCampId = _camp.Id;
                _campPullFailures = 0;
            }
            if (++_campPullFailures < UnreachablePullsBeforeCampAbandon)
                return false;

            _campPullFailures = 0;
            if (AutonomousCampRouteQuarantine.ReportFailure(_camp.Id, bot.DatabaseID))
                Log.Warn($"AUTONOMOUS_CAMP_ROUTE_QUARANTINE camp=\"{_camp.Id}\" target=\"{_camp.MonsterName}\" " +
                         $"zone=\"{_camp.ZoneName}\" bots={AutonomousCampRouteQuarantine.DistinctBotsToQuarantine} " +
                         $"hours={AutonomousCampRouteQuarantine.QuarantineDuration.TotalHours:0} reason=unreachable-pulls");
            Log.Warn($"AUTONOMOUS_CAMP_UNREACHABLE_PULLS bot={bot.Name} id={bot.DatabaseID} level={bot.Level} " +
                     $"class=\"{bot.ClassName}\" camp=\"{_camp.Id}\" target=\"{_camp.MonsterName}\" " +
                     $"region={bot.CurrentRegionID} x={bot.X} y={bot.Y} z={bot.Z}");
            AbandonCamp(bot, $"{UnreachablePullsBeforeCampAbandon} pulls in a row never reached a {_camp.MonsterName}");
            return true;
        }

        private static bool ReleaseSavageMeleePullTarget(BotBrain brain, GameBot bot, GameNPC target)
        {
            brain.RemoveFromAggroList(target);
            if (bot.TargetObject == target)
            {
                bot.StopAttack();
                bot.TargetObject = null;
            }
            if (bot.FollowTarget == target)
            {
                bot.StopFollowing();
                bot.StopMovingOnPath();
                bot.StopMoving();
            }
            if (!brain.HasAggro && brain.FSM.GetCurrentState()?.StateType == eFSMStateType.AGGRO)
                brain.FSM.SetCurrentState(eFSMStateType.IDLE);
            return !brain.HasAggro;
        }

        private bool ObserveSavageMeleePull(BotBrain brain, GameBot bot)
        {
            GameNPC target = _savageMeleePullTarget;
            if (target == null)
                return false;

            if (_savageMeleePullCampId.Length == 0 && _camp != null)
                _savageMeleePullCampId = _camp.Id;
            bool sameGoal = string.Equals(_savageMeleePullAssignmentId,
                bot.PersistentRecord?.ObjectiveAssignmentId ?? string.Empty, StringComparison.Ordinal) &&
                _savageMeleePullGroup == bot.Group &&
                (_savageMeleePullCampId.Length == 0 ||
                    string.Equals(_savageMeleePullCampId, _camp?.Id ?? string.Empty,
                        StringComparison.Ordinal));
            if (!SavageBotCombatPolicy.IsMeleePullTargetValid(
                    target.IsAlive, target.ObjectState == GameObject.eObjectState.Active,
                    target.CurrentRegion == bot.CurrentRegion,
                    sameGoal) ||
                bot.IsPlayerLedGroup)
            {
                ClearSavageMeleePull();
                return false;
            }
            eCharacterClass pullClass = (eCharacterClass)bot.CharacterClass.ID;
            bool meleePuller = SavageBotCombatPolicy.MustMeleePull(pullClass) ||
                !BotBrain.PrefersSpellRange(bot.CharacterClass, bot.Group?.MemberCount > 1, true);

            // A real swing (including a miss), incoming hit, or health lost by
            // the target belongs to ordinary combat. Never cancel that fight.
            if (SavageBotCombatPolicy.HasMeleePullContact(
                    _savageMeleePullLastAttackTick, bot.LastAttackTick,
                    _savageMeleePullLastAttackedTick, bot.LastAttackedByEnemyTick,
                    _savageMeleePullTargetHealth, target.Health))
            {
                _campPullFailures = 0;
                ClearSavageMeleePull();
                return false;
            }

            // Crowd control prevents a legal approach; the native combat state
            // resumes once it ends. A long control effect is not a path failure.
            if (bot.IsCrowdControlled)
                return false;

            long nowTick = GameLoop.GameLoopTime;
            Vector3 position = new(bot.X, bot.Y, bot.Z);
            int distance = (int)bot.GetDistanceTo(target);
            if (SavageBotCombatPolicy.MadeMeleePullProgress(
                    _savageMeleePullLastPosition, position, _savageMeleePullLastDistance, distance))
            {
                _savageMeleePullLastPosition = position;
                _savageMeleePullLastDistance = distance;
                _savageMeleePullProgressTick = nowTick;
                _savageMeleePullRetried = false;
            }

            switch (SavageBotCombatPolicy.EvaluatePull(pullClass, nowTick, _savageMeleePullStartedTick,
                        _savageMeleePullProgressTick, _savageMeleePullRetried))
            {
                case SavageBotCombatPolicy.MeleePullDecision.RetryApproach:
                    _savageMeleePullRetried = true;
                    bot.WakeRecoveryRest();
                    if (!meleePuller)
                    {
                        // Casters: open with the pet again and walk well inside
                        // spell range; the brain keeps that closer range for a while.
                        bot.ControlledBrain?.Attack(target);
                        brain.RequestCloserSpellApproach(nowTick + SavageBotCombatPolicy.PullGiveUpAfterNoProgressMilliseconds);
                        bot.ForcePathReplot();
                    }
                    else if (BotRangedCombat.UsesAutonomousBowPositioning(bot) && distance <= ArcherStallMeleeDistance)
                    {
                        // Archer stalled near its target without releasing a shot:
                        // fight it in melee for a while (the brain honours this and
                        // the native melee follow closes the last few steps).
                        // Ending the stalled draw lets the brain's melee path pick
                        // the right melee weapon and start the attack next turn.
                        brain.RequestArcherMeleeFallback(nowTick + ArcherMeleeFallbackMilliseconds);
                        bot.StopAttack();
                    }
                    else if (distance > bot.MeleeAttackRange)
                    {
                        bot.StopFollowing();
                        bot.ForcePathReplot();
                        bot.Follow(target, bot.StickMinimumRange, BotBrain.MAX_AGGRO_LIST_DISTANCE);
                    }
                    else
                        bot.StartAttack(target);
                    break;

                case SavageBotCombatPolicy.MeleePullDecision.GiveUp:
                    // A camp monster the walk found no path to is set aside for a long time (PvE camps only: a keep or a patrol is not a camp to pull).
                    bool noPath = _camp != null && !IsKeepOrKeepPatrolDestination(_camp) &&
                        (bot.movementComponent as NpcMovementComponent)?.LastPathfindingStatus == PathfindingStatus.NoPathFound;
                    long retryAfter = nowTick + SavageBotCombatPolicy.FailedPullRetryMilliseconds(noPath);
                    _failedSavageMeleePullTargets[target.ObjectID] = retryAfter;
                    bot.TempProperties.SetProperty(FailedSavageMeleePullHandoffKey,
                        new FailedSavageMeleePullHandoff(target.ObjectID, target.CurrentRegionID,
                            bot.Group, bot.PersistentRecord?.ObjectiveAssignmentId ?? string.Empty,
                            retryAfter));
                    bool noOtherAggro = ReleaseSavageMeleePullTarget(brain, bot, target);
                    ClearSavageMeleePull();
                    _nextTargetSearchTick = nowTick + 1_500;
                    SetStatus(bot, meleePuller ? "Seeking another melee pull" : "Seeking another pull", GoalText(),
                        "The selected target was never reached or hit; trying another live spawn",
                        target.Name, _camp?.ZoneName ?? string.Empty);
                    if (SavageBotCombatPolicy.MustMeleePull(pullClass))
                        Log.Warn($"SAVAGE_MELEE_PULL_TIMEOUT bot={bot.Name} target={target.Name} region={bot.CurrentRegionID} x={bot.X} y={bot.Y} z={bot.Z}");
                    else if (DiagnosticLog.Allow(
                                 _groupDirective?.IsDynamic == true
                                     ? $"pull-timeout:{_groupDirective.GroupId}"
                                     : $"pull-timeout:bot:{bot.DatabaseID}",
                                 nowTick, DiagnosticWindowMilliseconds, out int suppressed))
                        Log.Info($"AUTONOMOUS_PULL_TIMEOUT bot={bot.Name} class={pullClass} level={bot.Level} target=\"{target.Name}\" " +
                            $"targetLevel={target.Level} distance={distance} casting={bot.IsCasting} " +
                            $"pendingCast={bot.castingComponent?.HasPendingSkillRequests == true} resting={bot.IsRecoveryResting} " +
                            $"manaPercent={bot.ManaPercent} moving={bot.IsMoving} pet={bot.ControlledBrain?.Body?.Name ?? "none"} " +
                            $"region={bot.CurrentRegionID} x={bot.X} y={bot.Y} z={bot.Z} " +
                            // Owner 2026-11-18: what was missing to tell why a pull never started.
                            $"group={(bot.Group == null ? "solo" : _groupDirective?.GroupId ?? bot.Group.GetHashCode().ToString())} " +
                            $"groupSize={bot.Group?.MemberCount ?? 1} puller={_groupDirective?.Puller == bot} " +
                            $"targetPos={target.X},{target.Y},{target.Z} dz={target.Z - bot.Z} " +
                            $"brainState={brain.FSM.GetCurrentState()?.StateType.ToString() ?? "none"} hasAggro={brain.HasAggro} " +
                            $"attacking={bot.IsAttacking} movingOnPath={bot.IsMovingOnPath} " +
                            $"following={bot.FollowTarget?.Name ?? "none"} botTarget={bot.TargetObject?.Name ?? "none"} " +
                            $"targetBrain={target.Brain?.GetType().Name ?? "none"} targetBrainRunning={target.Brain?.ServiceObjectId.IsSet} " +
                            $"targetBrainActive={target.Brain?.IsActive} targetAggroLevel={(target.Brain as StandardMobBrain)?.AggroLevel} " +
                            $"camp=\"{_camp?.Id ?? string.Empty}\" " +
                            // 2026-11-18 (Conellan, 6 timeouts at 3,800-4,300 units, standing still, brain IDLE): what the mover was doing, to tell a
                            // pull that never asked to walk from a walk that found no route. Diagnostics only.
                            $"horizontal={(int)Vector2.Distance(new(bot.X, bot.Y), new(target.X, target.Y))} " +
                            $"path={(bot.movementComponent as NpcMovementComponent)?.LastPathfindingStatus.ToString() ?? "-"} " +
                            $"mover=\"{(bot.movementComponent is NpcMovementComponent mover ? mover.DescribeRouteState() : "-")}\" " +
                            $"startedAgoMs={nowTick - _savageMeleePullStartedTick} progressAgoMs={nowTick - _savageMeleePullProgressTick} " +
                            $"retried={_savageMeleePullRetried}" + LogRateLimiter.SuppressedSuffix(suppressed));
                    if (AbandonCampAfterUnreachablePulls(bot))
                        return true;
                    return noOtherAggro;
            }

            // The weapon action can drop an invalid target before the next
            // controller pulse. Keep this one bounded approach alive without
            // resetting its progress clock or choosing the same spawn anew.
            if (!brain.HasAggro && !bot.IsAttacking)
            {
                bot.WakeRecoveryRest();
                bot.TargetObject = target;
                brain.AddToAggroList(target, Math.Max(25, target.EffectiveLevel * 10));
                brain.CommitDungeonPull(target);
                if (brain.FSM.GetCurrentState()?.StateType != eFSMStateType.AGGRO)
                    brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
            }
            return false;
        }

        private bool WorkCamp(BotBrain brain, GameBot bot)
        {
            if (HoldBeforeNewGroupPull(brain, bot)) return true;
            if (bot.GoalDiagnosticAttempt is { ArrivedUtc: null } attempt)
                attempt.Arrive(DateTime.UtcNow);
            // Group support resolves before personal recovery. A healer tops up
            // the party, and BotBrain's earlier maintenance pass refreshes
            // expired buffs, before this actor spends power by sitting down.
            if (brain.CheckHeals())
                return true;
            if (HandleCampRecovery(bot, _recoverBeforeNextCampTarget))
                return true;

            _recoverBeforeNextCampTarget = false;

            if (GameLoop.GameLoopTime < _nextTargetSearchTick)
                return true;
            _nextTargetSearchTick = GameLoop.GameLoopTime + 900 + bot.ObjectID % 500;

            GameNPC target = FindCampTarget(bot);
            // A level-up can turn a whole low-level camp grey. Those kills give no
            // experience, so a solo bot fought on in place until the stuck watchdog
            // rescued it fifteen minutes later. Targets are sorted by con, so a grey
            // pick means nothing better is near: plan a camp for the new level.
            if (target != null && bot.Group == null && !_camp.IsDungeon &&
                ConLevels.GetConColor(bot.GetConLevel(target)) == ConColor.GREY)
            {
                Log.Info($"AUTONOMOUS_CAMP_OUTLEVELED bot={bot.Name} id={bot.DatabaseID} level={bot.Level} " +
                         $"class=\"{bot.ClassName}\" camp=\"{_camp.Id}\" target=\"{target.Name}\" targetLevel={target.Level}");
                AbandonCamp(bot, $"Outleveled {_camp.MonsterName}; the camp no longer gives experience");
                return true;
            }
            if (target != null)
            {
                AutonomousPveAggroPolicy.WakeForPull(bot, target);
                if (AutonomousDefensivePull.TryBeginFlyingHandoff(bot, target))
                {
                    SetStatus(bot, $"Ranged pulling {target.Name}", GoalText(),
                        "The designated puller handed an unreachable flying target to a ranged party member",
                        target.Name, _camp.ZoneName);
                    return true;
                }
                if (GuardDungeonTravel(bot, new(target.X, target.Y, target.Z)))
                    return !brain.HasAggro;
                _emptyCampSinceTick = 0;
                _reportedEmptySharedCampId = string.Empty;
                _patrolDestination = null;
                bot.StopMovingOnPath();
                bot.StopMoving();
                if (!SavageBotCombatPolicy.MustMeleePull((eCharacterClass)bot.CharacterClass.ID) &&
                    AutonomousDefensivePull.TryBegin(bot, target))
                {
                    SetStatus(bot, $"Ranged pulling {target.Name}", GoalText(),
                        "Party holds formation; the ranged puller brings the target back before everyone engages",
                        target.Name, _camp.ZoneName);
                    return true;
                }
                bot.TargetObject = target;
                _lastEngagedCon = ConLevels.GetConColor(bot.GetConLevel(target));
                AutonomousBotGroupCoordinator.MarkCombatObserved(bot.Group);
                brain.AddToAggroList(target, Math.Max(25, target.EffectiveLevel * 10));
                brain.CommitDungeonPull(target);
                brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
                // Every class's pull is watched (Savages keep their own timings):
                // a pull that never connects is retried once, then abandoned
                // for another spawn instead of freezing until the stuck watchdog.
                BeginSavageMeleePull(bot, target);
                SetStatus(bot, $"Pulling {target.Name}", GoalText(),
                    $"Selected level {target.EffectiveLevel} {target.Name} at the live camp", target.Name, _camp.ZoneName);
                AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Objective);
                return false;
            }

            _emptyCampSinceTick = _emptyCampSinceTick == 0 ? GameLoop.GameLoopTime : _emptyCampSinceTick;
            if (GameLoop.GameLoopTime - _emptyCampSinceTick >= EmptyCampReplanMilliseconds)
            {
                if (AutonomousBotGroupCoordinator.ShouldHoldCampThroughRespawn(_groupDirective))
                {
                    if (!string.Equals(_reportedEmptySharedCampId, _camp.Id, StringComparison.Ordinal))
                    {
                        _reportedEmptySharedCampId = _camp.Id;
                        AutonomousBotGroupCoordinator.ReportCampTemporarilyEmpty(
                            bot, GameLoop.GameLoopTime - _emptyCampSinceTick);
                    }
                    long waited = GameLoop.GameLoopTime - _emptyCampSinceTick;
                    if (waited >= EmptyGroupCampRoamMilliseconds &&
                        TryFindSameGoalSearchAnchor(bot, out Vector3 nextAnchor) &&
                        AutonomousBotGroupCoordinator.TryRepositionEmptyCamp(bot, _camp.Id, nextAnchor, waited))
                    {
                        _emptyCampSinceTick = 0;
                        _reportedEmptySharedCampId = string.Empty;
                        _patrolDestination = null;
                        ResetRouteOrderState();
                        _groupDirective = AutonomousBotGroupCoordinator.Pulse(bot);
                        if (_groupDirective?.Camp != null)
                            _camp = FromSharedCamp(_groupDirective.Camp);
                        SetStatus(bot, $"Searching another {_camp.MonsterName} spawn", GoalText(),
                            "The party kept its original goal and is moving together to another verified spawn point",
                            _camp.MonsterName, _camp.ZoneName);
                        return true;
                    }
                    _patrolDestination = null;
                    bot.StopMovingOnPath();
                    bot.StopMoving();
                    SetStatus(bot, $"Waiting for {_camp.MonsterName} to respawn", GoalText(),
                        "The party keeps its selected grind goal and will resume pulling when a live target returns",
                        _camp.MonsterName, _camp.ZoneName);
                    return true;
                }
                if (_camp.RegionId == AutonomousDarknessFallsPolicy.RegionId &&
                    (bot.Group?.MemberCount ?? 1) <= 1)
                {
                    // One certified DF room can contain only one spawn. Its
                    // ordinary respawn is longer than the outdoor empty-camp
                    // timeout. First try another live, certified room in this
                    // realm's wing; otherwise allow the original to respawn.
                    if (TryContinueNearbyDarknessFallsGrind(bot)) return true;
                    if (GameLoop.GameLoopTime - _emptyCampSinceTick <
                        DarknessFallsSoloRespawnHoldMilliseconds)
                    {
                        _patrolDestination = null;
                        bot.StopMovingOnPath();
                        bot.StopMoving();
                        SetStatus(bot, $"Waiting for {_camp.MonsterName} to respawn", GoalText(),
                            "No reachable live copy remains in this wing; holding the certified room for its respawn",
                            _camp.MonsterName, _camp.ZoneName);
                        return true;
                    }
                }
                AbandonCamp(bot, $"No live {_camp.MonsterName} remained at the camp");
                return true;
            }

            PatrolCamp(bot);
            if (_camp == null) return true;
            SetStatus(bot, $"Searching the {_camp.MonsterName} camp", GoalText(),
                $"Scanning within {TargetSearchRadius:N0} units and moving between nearby spawn points for the assigned target",
                _camp.MonsterName, _camp.ZoneName);
            return true;
        }

        private long _nextSameGoalAnchorSearchTick;
        private bool TryFindSameGoalSearchAnchor(GameBot bot, out Vector3 anchor)
        {
            anchor = default;
            if (_camp == null || bot?.CurrentRegion == null)
                return false;
            // A DF goal is one certified room/wing, not every creature of the
            // same name in the entire shared dungeon.  Never roam through the
            // center into an enemy entrance wing after its local pack dies.
            if (_camp.RegionId == AutonomousDarknessFallsPolicy.RegionId)
                return false;
            long now = GameLoop.GameLoopTime;
            if (now < _nextSameGoalAnchorSearchTick) return false;
            _nextSameGoalAnchorSearchTick = now + 15_000;
            Vector3 currentAnchor = new(_camp.X, _camp.Y, _camp.Z);
            // A catalog cell is a spawn location, not evidence that a creature
            // is alive there. Prefer a real, same-name target and its connected
            // approach. This is a search route, not a through-wall attack: the
            // normal corridor clearing, rest, formation and attack LOS remain.
            if (bot.CurrentZone != null)
            {
                IPathfindingMgr nav = PathfindingProvider.Instance;
                foreach (GameNPC npc in bot.GetNPCsInRadius(TargetSearchRadius)
                    .Where(npc => npc.IsAlive && IsExperienceMonster(npc) && npc.CurrentRegionID == _camp.RegionId &&
                        npc.CurrentZone == bot.CurrentZone && GameServer.ServerRules.IsAllowedToAttack(bot, npc, true) &&
                        string.Equals(npc.Name, _camp.MonsterName, StringComparison.OrdinalIgnoreCase) &&
                        !AutonomousAuditedCampPolicy.IsBotExcludedNpc(npc) &&
                        Vector3.DistanceSquared(currentAnchor, new(npc.X, npc.Y, npc.Z)) >= 300 * 300)
                    .OrderBy(npc => bot.GetDistanceTo(npc)).Take(16))
                {
                    Vector3 target = new(npc.X, npc.Y, npc.Z);
                    if (AutonomousZonePointApproach.TryResolve(nav, bot.CurrentZone,
                            new(bot.X, bot.Y, bot.Z), target, 112, out Vector3 approach) &&
                        nav.HasLineOfSight(bot.CurrentZone, approach, target, nav.DefaultFilters) &&
                        AutonomousZoneItinerary.HasCompleteCorridor(nav, bot.CurrentZone, approach, new(bot.X, bot.Y, bot.Z)))
                    {
                        anchor = approach;
                        return true;
                    }
                }
            }
            CampCatalogCell candidate = CampCatalogSnapshot()
                .Where(cell => cell.RegionId == _camp.RegionId && cell.IsDungeon == _camp.IsDungeon &&
                               string.Equals(cell.MonsterName, _camp.MonsterName, StringComparison.OrdinalIgnoreCase) &&
                               Vector2.DistanceSquared(new(bot.X, bot.Y), new(cell.X, cell.Y)) <=
                                   TargetSearchRadius * TargetSearchRadius &&
                               Vector3.DistanceSquared(currentAnchor, new(cell.X, cell.Y, cell.Z)) >= 300 * 300)
                .OrderBy(cell => Vector2.DistanceSquared(new(bot.X, bot.Y), new(cell.X, cell.Y)))
                .ThenBy(cell => cell.Id, StringComparer.Ordinal)
                .FirstOrDefault(cell =>
                    AutonomousDungeonTargetRoute.CanReach(PathfindingProvider.Instance, bot.CurrentZone,
                        new(bot.X, bot.Y, bot.Z), new(cell.X, cell.Y, cell.Z)));
            if (candidate == null)
                return false;
            anchor = new(candidate.X, candidate.Y, candidate.Z);
            return true;
        }

        private static bool IsKeepOrKeepPatrolDestination(CampDestination destination) =>
            destination != null && (destination.Id.StartsWith("rvr-keep-", StringComparison.Ordinal) ||
                                    destination.Id.StartsWith("rvr-roam-", StringComparison.Ordinal));

        private bool StageSoloRvrAtBorderKeep(GameBot bot)
        {
            // Owner 2026-10-31: a level-50 bot on its own goes back to its border keep and waits there for a group; only an ambusher
            // (a stealth class, not the Minstrel) goes on roaming by itself. It used to roam from where it was once in the frontier.
            bool ambusher = bot.Group == null && AutonomousRvrFormation.IsAmbusher(false, (eCharacterClass)bot.CharacterClass.ID);
            if (ambusher && (_soloRvrBorderStaged || IsInFrontier(bot)))
            {
                _soloRvrBorderStaged = true;
                return true;
            }

            // The nearer of the realm's two border keeps, kept for this staging (the staging point belongs to it).
            if (_soloRvrBorderKeep == null && AutonomousRvrStaging.TryGetNearestBorderKeep(bot, out var nearest))
            {
                _soloRvrBorderKeep = nearest;
                Log.Info($"RVR_BORDER_STAGING bot={bot.Name} id={bot.DatabaseID} realm={GlobalConstants.RealmToName(bot.Realm)} keep=\"{nearest.Name}\" from={bot.CurrentRegionID}:{bot.X},{bot.Y}");
            }
            if (_soloRvrBorderKeep is not AutonomousRvrStaging.BorderKeep keep)
            {
                SetRvrStatus(bot, "Awaiting a border keep", "Stage safely before frontier roaming",
                    "No realm border-keep contract is configured");
                return false;
            }

            Vector3 destination;
            // Owner 2026-11-13: where the owner marked an area inside the keep, each bot waits at a place of its own in it.
            bool ownPlace = false;
            if (_soloRvrStagingPoint.HasValue)
            {
                destination = _soloRvrStagingPoint.Value;
                ownPlace = _soloRvrStagingInOwnArea;
            }
            else if (TryResolveOwnWaitingPlace(bot, keep, out destination))
            {
                _soloRvrStagingPoint = destination;
                _soloRvrStagingInOwnArea = ownPlace = true;
            }
            else if (TryResolveRvrBorderStaging(keep, out destination, bot.DatabaseID, AutonomousRvrLogin.Pad(bot.Realm)))
                _soloRvrStagingPoint = destination;
            else
            {
                SetRvrStatus(bot, $"Awaiting {keep.Name}", "Stage safely before frontier roaming",
                    "The border keep has no currently validated connected staging floor");
                return false;
            }
            if (bot.CurrentRegionID == keep.RegionId &&
                Distance(bot.X, bot.Y, (int)destination.X, (int)destination.Y) <= (ownPlace ? 150 : 650))
            {
                _soloRvrBorderStaged = true;
                bot.StopMovingOnPath();
                bot.StopMoving();
                // Owner 2026-11-14: in its own place of the area a bot faces a direction of its own, once per place, not the way it walked in.
                if (ownPlace && _soloRvrFacedAt != destination)
                {
                    _soloRvrFacedAt = destination;
                    bot.TurnTo(AutonomousRvrWaitingAreas.Facing(bot.DatabaseID));
                }
                if (ambusher)
                {
                    SetRvrStatus(bot, $"Staged at {keep.Name}", "Enter the frontier and roam for enemy forces",
                        "Safe border staging complete; selecting a frontier objective", destination: keep.Name);
                    return true;
                }
                SetRvrStatus(bot, $"Waiting at {keep.Name} for a group", "Find a group of eight",
                    "A level-50 bot on its own waits at its border keep until a group forms", destination: keep.Name);
                return false;
            }

            if (AutonomousRvrStaging.CrossesFrontiers(bot.CurrentRegionID, keep.RegionId))
            {
                // Owner 2026-11-17: between two frontiers there is no road. The party walks to its own realm's border keep of the
                // frontier it is in (Castle Sauvage, Odin, Emain), every member takes the medallion there, and the party reassembles
                // on the other side. The cross-region search could only fail and move the leader away from its party.
                CampDestination stage = new($"rvr-stage-{bot.Realm}", keep.Name, keep.Name, keep.RegionId,
                    (int)destination.X, (int)destination.Y, (int)destination.Z, 0, false, false);
                bool boarding = TryFrontierTransport(bot, stage);
                if (!boarding)
                {
                    bot.StopMovingOnPath();
                    bot.StopMoving();
                }
                SetRvrStatus(bot, $"Traveling to {keep.Name}", "Stage safely before frontier roaming",
                    "Crossing to the realm border keep through the frontier teleporter", destination: keep.Name);
                return false;
            }

            if (bot.CurrentRegionID != keep.RegionId)
            {
                CampDestination previous = _camp;
                _camp = new($"rvr-stage-{bot.Realm}", keep.Name, keep.Name, keep.RegionId,
                    (int)destination.X, (int)destination.Y, (int)destination.Z, 0, false, false);
                bool moving = TravelAcrossRegions(bot);
                _camp = previous;
                SetRvrStatus(bot, $"Traveling to {keep.Name}", "Stage safely before frontier roaming",
                    "Using the normal collision-safe cross-region route to the realm border keep", destination: keep.Name);
                return moving;
            }

            if (!TryBeginFasterStableRoute(bot, destination, keep.Name))
                IssuePath(bot, destination);
            SetRvrStatus(bot, $"Traveling to {keep.Name}", "Stage safely before frontier roaming",
                "Approaching the safe faction-side border staging point", destination: keep.Name);
            return false;
        }

        private bool _soloRvrStagingInOwnArea;

        private Vector3? _soloRvrFacedAt;

        private string _disbandingGroupId = string.Empty;

        private long _supportStandingSince, _supportLastTick, _supportNextLog;

        /// <summary>
        /// Owner 2026-11-16 (diagnostics only): a member that walked to a fighting comrade and stands beside it for a minute still
        /// has no enemy of its own (a tank beside a comrade that is hit and does not strike back). One line, at most every two minutes,
        /// says what the threat scan sees around it and why it does not take the nearest enemy.
        /// </summary>
        private void DiagnoseSupportWithoutTarget(GameBot bot, GameBot ally)
        {
            long now = GameLoop.GameLoopTime;
            if (now - _supportLastTick > 5_000)
                _supportStandingSince = 0;
            _supportLastTick = now;
            if (bot.GetDistanceTo(ally) > 150)
            {
                _supportStandingSince = 0;
                return;
            }
            if (_supportStandingSince == 0)
                _supportStandingSince = now;
            if (now - _supportStandingSince < 60_000 || now < _supportNextLog)
                return;
            _supportNextLog = now + 120_000;
            try
            {
                var nav = PathfindingProvider.Instance;
                var enemies = bot.GetPlayersInRadius(TargetSearchRadius).Cast<GameLiving>()
                    .Concat(bot.GetNPCsInRadius(TargetSearchRadius).OfType<GameBot>())
                    .Where(target => target != bot && target.Realm != bot.Realm && target.Realm != eRealm.None)
                    .OrderBy(bot.GetDistanceTo).Take(4)
                    .Select(target => $"{target.Name}({(target is GamePlayer ? "player" : "bot")} d={bot.GetDistanceTo(target)} dz={target.Z - bot.Z} " +
                        $"alive={target.IsAlive} stealth={target.IsStealthed} ignored={IsIgnoredPvpTarget(target)} " +
                        $"allowed={GameServer.ServerRules.IsAllowedToAttack(bot, target, true)} safe={IsSafeArea(target)} " +
                        $"los={nav.HasLineOfSight(bot.CurrentZone, new(bot.X, bot.Y, bot.Z), new(target.X, target.Y, target.Z), nav.DefaultFilters)} " +
                        $"ccProtected={BotPvpCrowdControl.Protected(bot, target)} mezzed={target.IsMezzed} " +
                        $"hitsAlly={target.TargetObject == ally} targetsMe={target.TargetObject == bot})");
                BotBrain brain = bot.Brain as BotBrain;
                Log.Info($"AUTONOMOUS_SUPPORT_WITHOUT_TARGET bot={bot.Name} id={bot.DatabaseID} class={bot.CharacterClass?.Name} ally=\"{ally.Name}\" " +
                         $"seconds={(now - _supportStandingSince) / 1000} region={bot.CurrentRegionID} position={bot.X},{bot.Y},{bot.Z} " +
                         $"hasAggro={brain?.HasAggro} inCombat={bot.InCombat} attacking={bot.IsAttacking} target=\"{bot.TargetObject?.Name}\" " +
                         $"battleground={IsBattleground(bot)} safeArea={IsSafeArea(bot)} enemies=[{string.Join("; ", enemies)}]");
            }
            catch (Exception exception)
            {
                Log.Warn($"AUTONOMOUS_SUPPORT_WITHOUT_TARGET diagnostic failed for {bot.Name}: {exception.Message}");
            }
        }

        private bool _waitingAtHomeBorderKeep;

        /// <summary>
        /// Owner 2026-11-16: the leader of a party that has nothing to do goes to the nearer of its realm's two border keeps (the staging
        /// of a bot on its own) and waits there until an order comes; the keep is chosen again from where it stands each time it starts waiting.
        /// </summary>
        private void WaitAtTheHomeBorderKeep(GameBot bot)
        {
            // Owner 2026-11-25: the whole party returns to the home border keep at 600/300 through the same helper.
            if (_groupDirective?.IsDynamic == true && _groupDirective.Leader == bot &&
                TryGroupTravel(bot, new AutonomousGroupTravelPolicy.Context(
                    "the home border keep", "rvr-home-keep", false, null)))
                return;
            if (!_waitingAtHomeBorderKeep)
            {
                _waitingAtHomeBorderKeep = true;
                _soloRvrBorderStaged = false;
                _soloRvrStagingPoint = null;
                _soloRvrStagingInOwnArea = false;
                _soloRvrBorderKeep = null;
            }
            StageSoloRvrAtBorderKeep(bot);
            if (_soloRvrBorderStaged && _soloRvrBorderKeep is AutonomousRvrStaging.BorderKeep keep)
                SetRvrStatus(bot, $"Waiting at {keep.Name}", "Wait for a siege, a defense or a free patrol zone",
                    "The party has no objective; it waits at its home border keep", destination: keep.Name);
        }

        /// <summary>
        /// Owner 2026-11-14: the leader of a group whose time is up goes to the nearest border keep (the staging of a bot on its own,
        /// with its crossings by teleporter). It stops for a fight and for the members like on any march, because it is reached from
        /// the same place as the other destinations, after the combat, the support and the leash.
        /// </summary>
        private bool LeadToTheBorderKeep(GameBot bot, AutonomousBotGroupCoordinator.Directive directive)
        {
            // Owner 2026-11-25: the return to the border keep uses the same 600/300 wait as every other group travel.
            if (directive.IsDynamic && directive.Leader == bot &&
                TryGroupTravel(bot, new AutonomousGroupTravelPolicy.Context(
                    "the border keep", "rvr-border-keep", false, null)))
                return true;
            if (!string.Equals(_disbandingGroupId, directive.GroupId, StringComparison.Ordinal))
            {
                _disbandingGroupId = directive.GroupId;
                // The destination of the march is over: a keep is chosen from where the leader stands now.
                _rvrDestination = null;
                _rvrApproachDestination = null;
                _rvrSharedEvent = false;
                _soloRvrBorderStaged = false;
                _soloRvrStagingPoint = null;
                _soloRvrStagingInOwnArea = false;
                _soloRvrBorderKeep = null;
                // Owner 2026-11-14: "il border keep più vicino": the one of the frontier the leader is in (its portal keep in an enemy
                // frontier), not the nearer of the two keeps of the home frontier.
                if (AutonomousRvrStaging.TryGetBorderKeepHere(bot, out AutonomousRvrStaging.BorderKeep nearest))
                {
                    _soloRvrBorderKeep = nearest;
                    Log.Info($"AUTONOMOUS_GROUP_DISBAND_KEEP group={directive.GroupId} leader=\"{bot.Name}\" keep=\"{nearest.Name}\" " +
                             $"region={nearest.RegionId} from={bot.CurrentRegionID}:{bot.X},{bot.Y}");
                }
            }
            StageSoloRvrAtBorderKeep(bot);
            if (_soloRvrBorderStaged)
            {
                bot.TempProperties.SetProperty(AutonomousBotGroupCoordinator.DisbandArrivedKey, true);
                SetRvrStatus(bot, "Disbanding the group at the border keep", directive.SharedGoal,
                    "At the border keep; the group dissolves when everybody is here");
            }
            else
                bot.TempProperties.RemoveProperty(AutonomousBotGroupCoordinator.DisbandArrivedKey);
            return true;
        }

        private static bool TryResolveOwnWaitingPlace(GameBot bot, AutonomousRvrStaging.BorderKeep keep, out Vector3 point)
        {
            point = default;
            if (!AutonomousRvrWaitingAreas.TryGet(keep.Name, out Vector2[] corners, out float z))
                return false;
            Zone zone = WorldMgr.GetRegion(keep.RegionId)?.GetZone((int)corners[0].X, (int)corners[0].Y);
            return AutonomousRvrWaitingAreas.TryChoosePoint(PathfindingProvider.Instance, zone, corners, z, bot.DatabaseID,
                floor => AutonomousRvrStaging.IsConnectedToKeep(keep, floor), out point);
        }

        private static bool TryResolveRvrBorderStaging(AutonomousRvrStaging.BorderKeep keep, out Vector3 point,
            long formationKey = 0, Vector3? preferred = null)
        {
            Region region = WorldMgr.GetRegion(keep.RegionId);
            foreach (Vector3 anchor in AutonomousRvrStaging.CandidateAnchors(keep, formationKey, preferred))
            {
                Zone zone = region?.GetZone((int)anchor.X, (int)anchor.Y);
                if (AutonomousRendezvousNavigation.TryChoosePoint(
                        PathfindingProvider.Instance, zone, anchor, out point) &&
                    AutonomousRvrStaging.IsConnectedToKeep(keep, point))
                    return true;
            }
            point = default;
            return false;
        }

        private bool HoldSoloDeathRecovery(GameBot bot)
        {
            bool full = AutonomousRestPolicy.IsFullyRecovered(bot.HealthPercent, bot.ManaPercent,
                bot.EndurancePercent, bot.MaxMana > 0);
            if (full && GameLoop.GameLoopTime >= _soloDeathRecoveryUntilTick)
            {
                _recoverAfterSoloDeath = false;
                bot.WakeRecoveryRest();
                return false;
            }

            bot.StopMovingOnPath();
            bot.StopMoving();
            if (!BotRestRecovery.BlocksRest(bot))
                bot.BeginRecoveryRest();
            SetStatus(bot, "Recovering after release", "Resume the safer solo XP route",
                full ? "Pausing after repeated defeats before another route" :
                $"Waiting for full health, power and endurance: HP {bot.HealthPercent}% • power {bot.ManaPercent}% • endurance {bot.EndurancePercent}%");
            return true;
        }

        private bool HandleCampRecovery(GameBot bot, bool requireFullRecovery = false)
        {
            bool usesPower = bot.MaxMana > 0;
            bool combatBlocked = BotRestRecovery.BlocksRest(bot);
            bool fullyRecovered = AutonomousRestPolicy.IsFullyRecovered(
                bot.HealthPercent, bot.ManaPercent, bot.EndurancePercent, usesPower);
            if (requireFullRecovery && !fullyRecovered && combatBlocked)
            {
                bot.WakeRecoveryRest();
                return true;
            }
            // This method is reached at the camp (or a cleared dungeon rest
            // point), so an outstanding patrol is cancelled when recovery starts.
            bool shouldRest = requireFullRecovery
                ? !combatBlocked && !fullyRecovered
                : AutonomousRestPolicy.ShouldRest(true, false, combatBlocked, bot.IsRecoveryResting,
                    bot.HealthPercent, bot.ManaPercent, bot.EndurancePercent, usesPower);
            if (!shouldRest)
            {
                _restingCamp = null;
                bot.WakeRecoveryRest();
                return false;
            }

            _restingCamp = _camp;
            bot.BeginRecoveryRest();
            SetStatus(bot, "Resting between pulls", GoalText(),
                $"At the live camp: HP {bot.HealthPercent}% • power {bot.ManaPercent}% • endurance {bot.EndurancePercent}%");
            return true;
        }

        private GameNPC FindCampTarget(GameBot bot)
        {
            bool savage = SavageBotCombatPolicy.MustMeleePull((eCharacterClass)bot.CharacterClass.ID);
            bool soloSavage = SavageBotCombatPolicy.NeedsVerifiedSoloPullRoute(
                (eCharacterClass)bot.CharacterClass.ID, _groupDirective?.IsDynamic == true,
                bot.CurrentZone?.IsDungeon == true || _camp.IsDungeon,
                AutonomousAuditedCampPolicy.RequiresVerifiedTargetRoute(_camp.RegionId, _camp.MonsterName) ||
                    IsSourceEmptyCamp(_camp.Id));
            long nowTick = GameLoop.GameLoopTime;
            if (nowTick >= _nextFailedSavageMeleePullPruneTick)
            {
                foreach (ushort id in _failedSavageMeleePullTargets
                    .Where(pair => pair.Value <= nowTick).Select(pair => pair.Key).ToArray())
                    _failedSavageMeleePullTargets.Remove(id);
                _nextFailedSavageMeleePullPruneTick = nowTick + 10_000;
            }
            if (nowTick >= _nextFailedTargetRoutePruneTick)
            {
                foreach (ushort id in _failedTargetRoutes
                    .Where(pair => nowTick < pair.Value.FailedAtTick ||
                        nowTick - pair.Value.FailedAtTick >=
                            AutonomousCampTargetRouteChecks.FailedRouteRetryMilliseconds)
                    .Select(pair => pair.Key).ToArray())
                    _failedTargetRoutes.Remove(id);
                _nextFailedTargetRoutePruneTick = nowTick + 10_000;
            }
            // Owner 2026-12-21: one proof per candidate across the three passes below, at most twelve per search.
            var routeChecks = new AutonomousCampTargetRouteChecks();
            GameNPC FindWithin(ushort radius, bool honorSetAside = true) => bot.GetNPCsInRadius(radius)
                // A monster the party's ranged pull could not draw is set aside for a while: the next target is pulled.
                .Where(npc => !honorSetAside || !AutonomousDefensivePull.IsTargetBlocked(bot.Group, npc))
                .Where(npc => IsExperienceMonster(npc) && npc.IsAlive && npc.CurrentRegionID == _camp.RegionId &&
                    !AutonomousAuditedCampPolicy.IsBotExcludedNpc(npc) &&
                    !AutonomousPveTargetPolicy.IsUnreachableFlyer(npc.Flags, npc.Z, bot.Z))
                .Where(npc => _camp.RegionId != AutonomousDarknessFallsPolicy.RegionId ||
                    AutonomousDarknessFallsNavigation.TryGetProof(npc.InternalID, out _))
                .Where(npc => _camp.RegionId != AutonomousDarknessFallsPolicy.RegionId ||
                    AutonomousDarknessFallsNavigation.IsInAssignedRoom(
                        new(_camp.X, _camp.Y, _camp.Z), new(npc.X, npc.Y, npc.Z)))
                // Planning owns level selection. Once assigned, neither solo
                // nor group execution may reject that named monster by level.
                .Where(npc => AutonomousPveTargetPolicy.IsAssignedTarget(
                    _camp.MonsterName, npc.Name, npc.EffectiveLevel))
                // Level 50 solo bots never pull below the solo camp floor (no waiting on a
                // rare green among greys: with none left the empty-camp timeout moves on).
                .Where(npc => _groupDirective?.IsDynamic == true ||
                    AutonomousSoloCampFloor.Allows(bot.Level, npc.EffectiveLevel))
                .Where(npc => !_failedSavageMeleePullTargets.TryGetValue(npc.ObjectID,
                    out long retryTick) || retryTick <= nowTick)
                // Ordinary outdoor Savages use the same live-target search as
                // other melee classes. Only dungeons and audited risky camps
                // require the extra reversible approach proof below.
                .Where(npc => GameServer.ServerRules.IsAllowedToAttack(bot, npc, true))
                .OrderByDescending(npc => _groupDirective?.IsDynamic == true ? npc.EffectiveLevel : 0)
                .ThenBy(npc => bot.GetDistanceTo(npc) + Math.Abs((int)ConLevels.GetConColor(bot.GetConLevel(npc))) * 220)
                // Run native checks only after cheap filters and sorting, and
                // stop at the first reachable target. Self-defense is handled
                // separately and must never be suppressed by this pull gate.
                .FirstOrDefault(npc =>
                {
                    // Dungeon line of sight is a pure navmesh raycast; testing
                    // it here (in sorted order) picks the same first target as
                    // filtering every candidate before the sort, with fewer casts.
                    if (bot.CurrentZone?.IsDungeon == true &&
                        !PathfindingProvider.Instance.HasLineOfSight(bot.CurrentZone, new(bot.X, bot.Y, bot.Z),
                            new(npc.X, npc.Y, npc.Z), PathfindingProvider.Instance.DefaultFilters))
                        return false;

                    bool verifyRoute = soloSavage || bot.CurrentZone?.IsDungeon == true ||
                        AutonomousAuditedCampPolicy.RequiresVerifiedTargetRoute(
                            npc.CurrentRegionID, npc.Name) ||
                        IsSourceEmptyCamp(_camp?.Id);
                    if (!verifyRoute)
                        return true;

                    Vector3 origin = new(bot.X, bot.Y, bot.Z);
                    Vector3 target = new(npc.X, npc.Y, npc.Z);
                    int originZoneId = bot.CurrentZone?.ID ?? 0;
                    int targetZoneId = npc.CurrentZone?.ID ?? 0;
                    // Owner 2026-12-21: a failed proof is remembered for every class, not only solo Savages.
                    if (_failedTargetRoutes.TryGetValue(npc.ObjectID, out var failure) &&
                        AutonomousCampTargetRouteChecks.ShouldDelayRetry(failure,
                            nowTick, bot.CurrentRegionID, originZoneId, targetZoneId, origin, target))
                        return false;

                    return routeChecks.IsReachable(npc.ObjectID, () =>
                    {
                        bool reachable = AutonomousDungeonTargetRoute.CanReach(
                            PathfindingProvider.Instance, bot.CurrentZone, origin, target);
                        if (!reachable && (npc.Flags & GameNPC.eFlags.FLYING) != 0 &&
                            AutonomousDefensivePull.CanAttemptFlyingHandoff(bot, npc))
                            reachable = true;
                        if (reachable)
                            _failedTargetRoutes.Remove(npc.ObjectID);
                        else
                            _failedTargetRoutes[npc.ObjectID] = new(nowTick, bot.CurrentRegionID,
                                originZoneId, targetZoneId, origin, target);
                        return reachable;
                    });
                });

            // Preserve the old cheap local lookup for ordinary pulls. Only an
            // empty local ring pays for the requested 5,000-unit expansion.
            // Only when every target is set aside is one of them pulled again.
            GameNPC found = FindWithin(ImmediateTargetSearchRadius) ?? FindWithin(TargetSearchRadius) ??
                   FindWithin(TargetSearchRadius, honorSetAside: false);
            if (found == null)
                TryCampSearchFloorStep(bot, routeChecks, nowTick);
            return found;
        }

        /// <summary>
        /// Owner 2026-12-22: every proved candidate failed. A bot left on a cut-off scrap of navmesh (it can be walked
        /// onto, nothing leads off it) failed all of them, turn after turn, until a move order happened to fail and the
        /// route recovery stepped it off (Wilisred, Dartmoor: three 2.2 s turns). The same floor step runs here: it does
        /// nothing when the bot has a local exit.
        /// </summary>
        private void TryCampSearchFloorStep(GameBot bot, AutonomousCampTargetRouteChecks routeChecks, long nowTick)
        {
            bool busy = bot.InCombat || bot.IsAttacking || bot.IsCasting || bot.IsOnStableMasterRoute ||
                (bot.Brain as BotBrain)?.HasAggro == true;
            if (!AutonomousCampTargetRouteChecks.ShouldTryFloorStep(routeChecks.Checks, routeChecks.Reached, busy,
                    bot.CurrentZone?.IsDungeon != false, nowTick, _nextCampSearchFloorStepTick))
                return;
            _nextCampSearchFloorStepTick = nowTick + AutonomousCampTargetRouteChecks.FloorStepRetryMilliseconds;
            Vector3 current = new(bot.X, bot.Y, bot.Z);
            if (!AutonomousNavigationSurface.TryNearestWalkableFloor(PathfindingProvider.Instance, bot.CurrentZone,
                    current, 300, out Vector3 floorStep) ||
                !bot.MoveInRegion(bot.CurrentRegionID, (int)floorStep.X, (int)floorStep.Y, (int)floorStep.Z, bot.Heading, true))
                return;
            Log.Info($"AUTONOMOUS_FLOOR_STEP bot={bot.Name} id={bot.DatabaseID} region={bot.CurrentRegionID} " +
                     $"from={(int)current.X},{(int)current.Y},{(int)current.Z} to={(int)floorStep.X},{(int)floorStep.Y},{(int)floorStep.Z} " +
                     $"distance={Vector2.Distance(new(current.X, current.Y), new(floorStep.X, floorStep.Y)):0} " +
                     $"reason=campSearch failedProofs={routeChecks.Checks}");
        }

        private void PatrolCamp(GameBot bot)
        {
            Vector3 current = new(bot.X, bot.Y, bot.Z);
            if (!_patrolDestination.HasValue || Vector3.DistanceSquared(current, _patrolDestination.Value) < 120 * 120)
            {
                if (_camp.IsDungeon)
                {
                    // Random points inside a radius can belong to another room
                    // or floor. Solo search follows the same proven same-goal
                    // corridor as a group; group anchor changes are coordinated
                    // by TryRepositionEmptyCamp after its existing wait period.
                    if (_groupDirective?.IsDynamic == true || !TryFindSameGoalSearchAnchor(bot, out Vector3 next))
                    {
                        bot.StopMovingOnPath();
                        bot.StopMoving();
                        return;
                    }
                    _patrolDestination = next;
                    _camp = _camp with { X = (int)Math.Round(next.X), Y = (int)Math.Round(next.Y), Z = (int)Math.Round(next.Z) };
                    _emptyCampSinceTick = 0;
                    _nextMoveOrderTick = 0;
                    IssuePath(bot, next);
                    return;
                }
                Vector3 center = new(_camp.X, _camp.Y, _camp.Z);
                Vector3? random = PathfindingProvider.Instance.GetRandomPoint(
                    bot.CurrentZone,
                    center,
                    850,
                    PathfindingProvider.Instance.DefaultFilters);
                _patrolDestination = random ?? center;
                _nextMoveOrderTick = 0;
            }
            IssuePath(bot, _patrolDestination.Value);
        }

        private void SelectCamp(GameBot bot)
        {
            if (_groupDirective?.IsDynamic == true && _groupDirective.Leader == bot &&
                AutonomousRealmRaid.TryJoin(bot, out var raid))
            {
                _camp = FromSharedCamp(raid.Camp);
                return;
            }
            if (!_hasCampCatalog)
            {
                _nextPlanTick = GameLoop.GameLoopTime + 250;
                SetStatus(bot, "Preparing live XP camps", "Find a reachable level-appropriate XP camp",
                    "Waiting for the first complete camp catalog; combat defense remains active");
                return;
            }
            _nextPlanTick = GameLoop.GameLoopTime + 30_000 + bot.ObjectID % 8_000;
            int groupSize = Math.Max(1, (int)(bot.Group?.MemberCount ?? 1));
            bool sharedGroup = _groupDirective?.IsDynamic == true;
            // Owner 2026-11-17: the level window that grows with the group's level is for the PvE groups only; the other shared
            // groups (the RvR parties) keep the window they always had.
            bool pveGroup = sharedGroup && _groupDirective.ObjectiveKind == eAutonomousObjectiveKind.GroupPve;
            int planningLevel = sharedGroup ? _groupDirective.AverageLevel : bot.Level;
            int highestMemberLevel = sharedGroup
                ? bot.Group.GetMembersInTheGroup().Max(member => member.EffectiveLevel) : bot.EffectiveLevel;
            int lowestMemberLevel = sharedGroup
                ? bot.Group.GetMembersInTheGroup().Min(member => (int)member.Level) : bot.Level;
            ConColor maximumTargetCon = MaximumTargetCon(groupSize);
            ConColor naturalMaximumTargetCon = NaturalMaximumTargetCon(groupSize);
            // Normal groups start at yellow-or-better, but every death retry is
            // allowed to step down through green. Grey creatures are rejected
            // when candidates are built and can never become a recovery goal.
            ConColor minimumTargetCon = _deathDifficultySteps > 0 || (_groupDirective?.WipePenalty ?? 0) > 0
                ? ConColor.GREEN
                : groupSize >= 2 ? ConColor.YELLOW : ConColor.GREEN;
            // A battleground has no zone connections; plan from the home region (the bot leaves by the exit).
            // Owner 2026-10-27: the battlegrounds are for bots on a battleground tour only and no longer offer PvE
            // camps: solo and group grinders went into the fighting there, died and released over and over.
            HashSet<ushort> reachableRegions = ReachableRegions(bot.Realm,
                BattlegroundBrackets.IsBattlegroundRegion(bot.CurrentRegionID) ? RealmRaidNeutralEvents.HomeRegion(bot.Realm) : bot.CurrentRegionID);
            HashSet<string> rejectedDungeons = AutonomousBotGroupCoordinator.RejectedDungeonCamps(bot);
            foreach (string id in _rejectedDungeonCamps.Where(pair => pair.Value <= GameLoop.GameLoopTime).Select(pair => pair.Key).ToArray())
                _rejectedDungeonCamps.Remove(id);
            foreach (string id in _recentFailedSoloCamps.Where(pair => pair.Value <= GameLoop.GameLoopTime).Select(pair => pair.Key).ToArray())
                _recentFailedSoloCamps.Remove(id);
            foreach (string name in _recentFailedSoloTargets.Where(pair => pair.Value <= GameLoop.GameLoopTime).Select(pair => pair.Key).ToArray())
                _recentFailedSoloTargets.Remove(name);
            rejectedDungeons.UnionWith(_rejectedDungeonCamps.Keys);
            Dictionary<string, CampDestination> destinations = new(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, (eRealm Wing, float Distance)> darknessFallsRoutes = new(StringComparer.OrdinalIgnoreCase);
            List<AutonomousBotDecisionEngine.Camp> camps = new();

            // The live world used to be regrouped by every individual bot.
            // With a large roster that meant thousands of full region/object
            // scans and navmesh random-point queries. One short-lived shared
            // catalog keeps actors real and live while making each bot's
            // realm/level/death filtering a cheap in-memory operation.
            foreach (CampCatalogCell cell in CampCatalogSnapshot()
                         .Where(cell => !rejectedDungeons.Contains(cell.Id) && reachableRegions.Contains(cell.RegionId) &&
                                        (sharedGroup || !_recentFailedSoloCamps.ContainsKey(cell.Id)) &&
                                        !AutonomousCampRouteQuarantine.IsQuarantined(cell.Id) &&
                                        (sharedGroup || !AutonomousCampDangerBench.IsBenched(cell.Id)) &&
                                        IsZoneAccessible(bot.Realm, cell.Zone, bot.CurrentRegionID) &&
                                        AutonomousOrdinaryPveRealmPolicy.CanAssignCamp(bot.Realm, cell.RegionId,
                                            cell.Zone?.ID ?? 0) &&
                                        AutonomousAuditedCampPolicy.CanAssignToParty(cell.Id, groupSize)))
            {
                // Filled into a reused buffer; only a camp that qualifies gets its own array (this per-cell
                // filter was the largest single allocation in a 30 s trace, 2026-10-17).
                int validCount = 0;
                if (_campLevelScratch.Length < cell.Levels.Length)
                    _campLevelScratch = new int[Math.Max(16, cell.Levels.Length)];
                foreach (int candidateLevel in cell.Levels)
                    if (IsValidCampLevel(candidateLevel))
                        _campLevelScratch[validCount++] = candidateLevel;
                if (validCount == 0 ||
                    !sharedGroup && !AutonomousSoloCampFloor.CampQualifies(bot.Level, validCount, cell.Levels.Length))
                    continue;
                int[] validLevels = _campLevelScratch.AsSpan(0, validCount).ToArray();

                bool IsValidCampLevel(int level)
                    {
                        if (sharedGroup)
                            return (pveGroup
                                    ? AutonomousGroupTargetPolicy.IsInWindowOrOneAbove(level, planningLevel,
                                        _groupDirective.PreferredLevelBonus)
                                    : level >= planningLevel + 3 &&
                                      level <= planningLevel + _groupDirective.PreferredLevelBonus) &&
                                ConLevels.GetConColor(ConLevels.GetConLevel(highestMemberLevel, level)) > ConColor.GREY;
                        ConColor con = ConLevels.GetConColor(ConLevels.GetConLevel(bot.EffectiveLevel, level));
                        // Retain every naturally valid non-grey option in the
                        // catalog. The requested death ceiling is applied below,
                        // allowing a safe fallback when that ceiling has no
                        // XP-bearing creature at this level.
                        return con >= ConColor.GREEN && con <= naturalMaximumTargetCon &&
                            AutonomousSoloCampFloor.Allows(bot.Level, level);
                    }

                // Solo bots keep Darkness Falls, but only once they can survive
                // it: level 25+ and targets that con blue or easier. (Solo
                // level 15-24 bots died there more than they killed.)
                if (cell.RegionId == AutonomousDarknessFallsPolicy.RegionId && !sharedGroup)
                {
                    if (bot.Level < AutonomousDarknessFallsPolicy.SoloMinimumLevel)
                        continue;
                    validLevels = validLevels.Where(level => ConLevels.GetConColor(
                        ConLevels.GetConLevel(bot.EffectiveLevel, level)) <= AutonomousDarknessFallsPolicy.SoloMaximumCon).ToArray();
                    if (validLevels.Length == 0)
                        continue;
                }
                if (cell.RegionId == AutonomousDarknessFallsPolicy.RegionId && sharedGroup &&
                    !AutonomousDarknessFallsPolicy.GroupMayEnter(lowestMemberLevel))
                    continue;

                if (cell.RegionId == AutonomousDarknessFallsPolicy.RegionId)
                {
                    float entryDistance = bot.Realm switch
                    {
                        eRealm.Albion => cell.DarknessFallsAlbionDistance,
                        eRealm.Midgard => cell.DarknessFallsMidgardDistance,
                        eRealm.Hibernia => cell.DarknessFallsHiberniaDistance,
                        _ => float.PositiveInfinity
                    };
                    float nearestEntranceDistance = MathF.Min(cell.DarknessFallsAlbionDistance,
                        MathF.Min(cell.DarknessFallsMidgardDistance, cell.DarknessFallsHiberniaDistance));
                    if (!AutonomousDarknessFallsNavigation.CanUseOrdinaryCamp(bot.Realm,
                            cell.DarknessFallsWing, validLevels.Min(), entryDistance,
                            nearestEntranceDistance)) continue;
                    darknessFallsRoutes[cell.Id] = (cell.DarknessFallsWing, entryDistance);
                }

                ConColor[] cons = validLevels
                    .Select(level => ConLevels.GetConColor(ConLevels.GetConLevel(bot.EffectiveLevel, level)))
                    .OrderBy(con => con)
                    .ToArray();
                int averageLevel = pveGroup
                    ? AutonomousGroupTargetPolicy.SelectPveGroupLevel(validLevels, planningLevel,
                        _groupDirective.PreferredLevelBonus)
                    : sharedGroup
                    ? AutonomousGroupTargetPolicy.SelectFixedEightManLevel(validLevels, planningLevel,
                        _groupDirective.PreferredLevelBonus)
                    : (int)Math.Round(validLevels.Average());

                destinations[cell.Id] = new(cell.Id, cell.MonsterName, cell.ZoneName, cell.RegionId,
                    cell.X, cell.Y, cell.Z, cell.LiveMobCount, cell.IsDungeon, cell.IsFrontier);
                camps.Add(new(
                    cell.Id,
                    cell.ZoneName,
                    cell.MonsterName,
                    bot.Realm,
                    cell.RegionId,
                    cons[0],
                    cons[cons.Length / 2],
                    true,
                    cell.IsDungeon,
                    cell.IsFrontier,
                    cell.LiveMobCount,
                    string.Equals(cell.Id, bot.PersistentRecord?.CurrentCampId, StringComparison.OrdinalIgnoreCase) ? bot.PersistentRecord.DeathCount : 0,
                    0,
                    averageLevel,
                    cell.IsDungeon ? AutonomousDungeonPopulationPolicy.Population(cell.RegionId) : 0,
                    cell.IsDungeon ? AutonomousDungeonPopulationPolicy.Capacity(cell.RegionId, cell.LiveMobCount) : 0,
                    IsClassicCamp(cell.RegionId, cell.IsDungeon, cell.IsFrontier)));
            }

            // Once realm/accessibility/level/con filters have been applied, each
            // distinct location is drawn in proportion to its live spawns (capped).
            // Distance, local density, and monster-name scoring may not pull a
            // population into one nearby camp.
            IEnumerable<AutonomousBotDecisionEngine.Camp> legal = camps.Where(camp =>
                camp.Reachable && camp.Realm == bot.Realm && camp.LiveMobCount > 0);
            // Owner 2026-11-01: a level-50 RvR party fights in the frontier, never in a dungeon; a dungeon camp is
            // what put ten of them inside Marfach Caverns and the Hall of the Corrupt, dying to the dungeon monsters
            // and pulling Aidon the Archwizard at level 75. Owner 2026-12-07: no exception, relic duty included.
            if (AutonomousRvrDungeonGuard.ShouldStayOutOfDungeons(AutonomousObjectiveAssignments.KindFor(bot)))
                legal = legal.Where(camp => !camp.IsDungeon &&
                                            !AutonomousRvrDungeonGuard.ExcludesRegion(bot, (ushort)camp.RegionId));
            // Owner 2026-11-01: a party refused the same doorway three times in a minute has no goal worth keeping - it is
            // standing at the dungeon mouth. Dropping the candidates sends it through the "choosing a new live goal" path.
            if (AutonomousRvrDungeonGuard.ShouldAbandonGoal(bot, GameLoop.GameLoopTime))
            {
                AutonomousRvrDungeonGuard.ClearRefusal(bot);
                legal = legal.Where(_ => false);
            }
            AutonomousBotDecisionEngine.PveEnvironment environment;
            if (sharedGroup)
            {
                // A party already inside Darkness Falls chooses its next camp
                // there when one fits. Walking a whole group back out through
                // the DF corridors to an outdoor camp failed repeatedly and
                // split parties (corpses outside, healers inside).
                GameBot partyLeader = _groupDirective.Leader ?? bot;
                if (partyLeader.CurrentRegionID == AutonomousDarknessFallsPolicy.RegionId)
                {
                    AutonomousBotDecisionEngine.Camp[] inside = legal
                        .Where(camp => camp.RegionId == AutonomousDarknessFallsPolicy.RegionId).ToArray();
                    if (inside.Length > 0)
                        legal = inside;
                }
                // Before the environment and the level are drawn: the best level may exist only in the frontier.
                if (pveGroup && _groupDirective.AvoidsFrontierCamps)
                    legal = AutonomousFrontierCampPolicy.OutsideFrontierFirst(legal.ToArray(),
                        camp => AutonomousFrontierCampPolicy.IsOutdoorFrontierCamp(camp.IsFrontier, camp.IsDungeon));
                // Pick dungeon versus outdoor while every valid group level is
                // still present. Selecting the exact level first could remove
                // every dungeon candidate before the preference was rolled.
                AutonomousBotDecisionEngine.Camp[] categoryCandidates = legal.ToArray();
                environment = AutonomousBotDecisionEngine.SelectPveEnvironment(
                    categoryCandidates, groupSize, planningLevel, Random.Shared);
                legal = categoryCandidates.Where(camp => environment == AutonomousBotDecisionEngine.PveEnvironment.Dungeon
                    ? camp.IsDungeon : !camp.IsDungeon);
                GameBot groupLeader = _groupDirective.Leader ?? bot;
                legal = AutonomousDungeonPolicy.PreferFirstCursedTombGroupCamps(legal,
                    formedGroup: true,
                    hasInteriorProgress: !AutonomousDungeonPolicy.IsCursedTombEntryStage(
                        groupLeader.CurrentRegionID, new Vector3(groupLeader.X, groupLeader.Y, groupLeader.Z)),
                    region: camp => camp.RegionId,
                    position: camp => new Vector3(destinations[camp.Id].X,
                        destinations[camp.Id].Y, destinations[camp.Id].Z));
                int selectedLevel = pveGroup
                    ? AutonomousGroupTargetPolicy.SelectPveGroupLevel(
                        legal.Select(camp => camp.AverageMobLevel), planningLevel, _groupDirective.PreferredLevelBonus)
                    : AutonomousGroupTargetPolicy.SelectFixedEightManLevel(
                        legal.Select(camp => camp.AverageMobLevel), planningLevel, _groupDirective.PreferredLevelBonus);
                legal = legal.Where(camp => camp.AverageMobLevel == selectedLevel);
            }
            else
            {
                legal = legal.Where(camp => camp.LowestCon >= minimumTargetCon && camp.TypicalCon <= maximumTargetCon);
                // A bot grinding while it waits for group matchmaking stays
                // outdoors: recruitment needs it in an overworld region, and a
                // dungeon camp would only be abandoned when the party forms.
                if (AutonomousObjectiveAssignments.IsAwaitingGroupMatchmaking(bot))
                    legal = legal.Where(camp => !camp.IsDungeon);
                legal = AutonomousDeathRecoveryPolicy.PreferFreshTargets(
                    legal, _recentFailedSoloTargets, GameLoop.GameLoopTime);
                AutonomousBotDecisionEngine.Camp[] categoryCandidates = legal.ToArray();
                environment = AutonomousBotDecisionEngine.SelectPveEnvironment(
                    categoryCandidates, groupSize, planningLevel, Random.Shared);
                legal = categoryCandidates.Where(camp => environment == AutonomousBotDecisionEngine.PveEnvironment.Dungeon
                    ? camp.IsDungeon : !camp.IsDungeon);
            }
            AutonomousBotDecisionEngine.Camp[] legalCells = legal.ToArray();
            if (darknessFallsRoutes.Count > 0 &&
                legalCells.Any(camp => camp.RegionId == AutonomousDarknessFallsPolicy.RegionId))
            {
                // Only DF changes its camp weighting: first keep own-wing
                // copies of a same-name monster, then choose nearby verified
                // rooms by actual navigated distance from this realm's entry.
                // All other dungeons retain their existing uniform draw.
                var df = AutonomousDarknessFallsNavigation.PreferEntranceSide(
                    legalCells.Where(camp => camp.RegionId == AutonomousDarknessFallsPolicy.RegionId),
                    bot.Realm, camp => camp.MonsterName, camp => camp.AverageMobLevel,
                    camp => darknessFallsRoutes[camp.Id].Wing,
                    camp => darknessFallsRoutes[camp.Id].Distance);
                legalCells = legalCells.Where(camp => camp.RegionId != AutonomousDarknessFallsPolicy.RegionId)
                    .Concat(df).ToArray();
            }
            // Less competition first: crowded camps only when every camp is crowded (AutonomousCampCompetition).
            bool pveGroupCamp = sharedGroup && pveGroup && _groupDirective?.IsDynamic == true;
            bool includePveReservations = AutonomousObjectiveAssignments.KindFor(bot) is
                eAutonomousObjectiveKind.GroupPve or eAutonomousObjectiveKind.SoloPve;
            legalCells = AutonomousCampCompetition.PreferQuiet(legalCells, camp => camp.Id, camp => camp.LiveMobCount,
                bot.PersistentRecord?.CurrentCampId, sharedGroup ? groupSize : 1, includePveReservations,
                _groupDirective?.GroupId);
            // This is the deployed selection point. Each distinct verified
            // location has one entry; outdoor draws are weighted by live spawns
            // (capped) with no distance or name preference.
            AutonomousBotDecisionEngine.Camp chosen = AutonomousBotDecisionEngine.SelectWithinEnvironment(
                legalCells, environment, Random.Shared);
            bool usedDeathFallback = false;
            if (chosen == null && !sharedGroup && _deathDifficultySteps > 0)
            {
                chosen = AutonomousBotDecisionEngine.SelectSafestAvailableAfterDeath(
                    AutonomousDeathRecoveryPolicy.PreferFreshTargets(
                        camps.Where(camp => camp.TypicalCon <= naturalMaximumTargetCon),
                        _recentFailedSoloTargets, GameLoop.GameLoopTime),
                    _lastFailedCampId,
                    _lastFailedTargetName,
                    Random.Shared);
                usedDeathFallback = chosen != null;
                if (usedDeathFallback)
                {
                    Log.Warn($"AUTONOMOUS_DEATH_TARGET_FALLBACK bot={bot.Name} id={bot.DatabaseID} " +
                             $"level={bot.Level} requested_max={maximumTargetCon} available_con={chosen.TypicalCon} " +
                             $"failed_target=\"{_lastFailedTargetName}\" selected=\"{chosen.MonsterName}\" camp={chosen.Id}");
                }
            }
            AutonomousBotDecisionEngine.Decision decision = chosen == null
                ? new(eAutonomousActivity.Travel, string.Empty, "No reachable level-valid XP-bearing spawn cell currently matches the objective.")
                : new(chosen.IsDungeon ? eAutonomousActivity.Dungeon : sharedGroup ? eAutonomousActivity.GroupGrind : eAutonomousActivity.Grind,
                    chosen.Id, usedDeathFallback
                        ? $"No {maximumTargetCon.ToString().ToLowerInvariant()}-or-easier XP camp exists; selected the safest available non-grey alternative."
                        : $"Selected a live {environment.ToString().ToLowerInvariant()} camp from {legalCells.Length:N0} reachable level-valid spawn cells.");
            if (!destinations.TryGetValue(decision.TargetId, out CampDestination selected))
                return;

            // A level-one bot cannot find a green XP mob. If planning selected
            // the safest available yellow instead, permit that same con here
            // for this camp only; never silently reject it as an empty camp.
            if (pveGroupCamp && _camp != null && !string.Equals(_camp.Id, selected.Id, StringComparison.Ordinal))
                AutonomousCampCompetition.ReleasePve(_camp.Id, _groupDirective.GroupId);
            _camp = sharedGroup ? selected with { TargetLevel = chosen.AverageMobLevel }
                : usedDeathFallback ? selected with { FallbackMaximumCon = chosen.TypicalCon } : selected;
            BeginCampDiagnostics(bot);
            _lastFailedCampId = string.Empty;
            _lastFailedTargetName = string.Empty;
            _campStartedTick = GameLoop.GameLoopTime;
            _emptyCampSinceTick = 0;
            _patrolDestination = null;
            _pendingStableChoice = null;
            bot.PersistentRecord.CurrentCampId = selected.Id;
            if (pveGroupCamp)
                AutonomousCampCompetition.TryReservePve(selected.Id, _groupDirective.GroupId,
                    Math.Max(1, groupSize), GameLoop.GameLoopTime);
            SetStatus(bot, $"Planning route to {selected.MonsterName}", GoalText(), decision.Reason,
                selected.MonsterName, selected.ZoneName, true);
        }

        private void BeginCampDiagnostics(GameBot bot)
        {
            try
            {
            if (!AutonomousDiagnosticsProperties.GoalAttempts || _camp == null)
                return;
            GameLiving[] members = bot.Group?.GetMembersInTheGroup().ToArray() ?? [bot];
            if (members.Length == 0) members = [bot];
            AutonomousGoalDiagnostics.Begin(bot, _camp.Id, _camp.MonsterName, _camp.ZoneName,
                _camp.RegionId, _camp.X, _camp.Y, _camp.Z, _groupDirective?.GroupId ?? string.Empty,
                members.Length, members.Average(member => member.Level),
                string.Join(",", members.Select(member => member is GameBot other ? other.ClassName : "Player")));
            }
            catch { } // Observability must never replan a working route.
        }

        private static CampCatalogCell[] CampCatalogSnapshot()
        {
            return Volatile.Read(ref _campCatalog);
        }

        public const int StarterCampMaximumMobLevel = 1;
        // First live run: 109 level 1-3 bots used 2-spawn camps and most goals
        // ended "no live wolf nipper remained". Fewer, fuller camps (ordinary
        // 4,200-unit cell, at least three spawns) hold a small crowd.
        private const int StarterCampMinimumSpawns = 3;
        internal const string StarterCampPrefix = "starter-live:";

        /// <summary>
        /// The authored catalogs (CapnBry, restored 1.65 spawns, audited
        /// anchors) contain almost no level 0-1 creatures, so a level 1 bot
        /// found nothing blue and was sent to yellow targets it could not beat.
        /// Real starter creatures around every home town (wolf nippers,
        /// green snakes, badger cubs, ...) become small live camps here, only
        /// where no authored camp already covers that creature nearby. Each
        /// anchor is an actual live spawn; the projection step then requires a
        /// walkable navmesh point and a complete corridor from the zone's
        /// stable master before the camp is published.
        /// </summary>
        private static void AddStarterCamps(List<CampCatalogCell> cells, CampMonster[] snapshot)
        {
            var covered = cells
                .GroupBy(cell => (cell.Zone?.ID ?? 0, cell.MonsterName.Trim().ToLowerInvariant()))
                .ToDictionary(group => group.Key, group => group.ToArray());
            foreach (var group in snapshot
                         .Where(npc => npc.EffectiveLevel <= StarterCampMaximumMobLevel &&
                                       npc.CurrentZone?.IsDungeon != true &&
                                       npc.CurrentZone?.ZoneRegion?.IsDungeon != true &&
                                       !IsFrontierZone(npc.CurrentRegionID, npc.CurrentZone.ID))
                         .GroupBy(npc => (npc.CurrentZone.ID, npc.CurrentRegionID,
                             CellX: npc.X / CampCellSize, CellY: npc.Y / CampCellSize,
                             Name: npc.Name.Trim().ToLowerInvariant())))
            {
                CampMonster[] members = group.ToArray();
                if (members.Length < StarterCampMinimumSpawns)
                    continue;
                float averageX = (float)members.Average(npc => npc.X);
                float averageY = (float)members.Average(npc => npc.Y);
                CampMonster representative = members
                    .OrderBy(npc => Math.Abs(npc.X - averageX) + Math.Abs(npc.Y - averageY))
                    .ThenBy(npc => npc.InternalId, StringComparer.Ordinal)
                    .First();
                if (covered.TryGetValue((group.Key.ID, group.Key.Name), out CampCatalogCell[] existing) &&
                    existing.Any(cell => DistanceSquared(cell.X, cell.Y, representative.X, representative.Y) <=
                        TargetSearchRadius * TargetSearchRadius))
                    continue;
                cells.Add(new CampCatalogCell(
                    $"{StarterCampPrefix}{group.Key.ID}:{group.Key.CurrentRegionID}:{group.Key.CellX}:{group.Key.CellY}:{group.Key.Name}",
                    representative.Name,
                    representative.CurrentZone.Description ?? representative.CurrentZone.ZoneRegion?.Description ?? $"region {group.Key.CurrentRegionID}",
                    group.Key.CurrentRegionID,
                    representative.X, representative.Y, representative.Z,
                    members.Select(npc => npc.EffectiveLevel).OrderBy(level => level).ToArray(),
                    members.Length, representative.CurrentZone, false, false));
            }
        }

        private static CampCatalogCell[] BuildCampCatalogDraft(CampMonster[] snapshot)
        {
                var cells = new List<CampCatalogCell>();
                Dictionary<(ushort ZoneId, string Name), CampMonster[]> liveByZoneAndName = snapshot
                    .GroupBy(npc => (npc.CurrentZone.ID, npc.Name.Trim().ToLowerInvariant()))
                    .ToDictionary(group => group.Key, group => group.ToArray());

                // These four audited camps advertised historical levels and
                // overlapping empty anchors, sometimes miles from a valid kill.
                // Use one real, level-specific spawn cluster; never change mobs.
                foreach (var cluster in snapshot.Where(npc =>
                             AutonomousAuditedCampPolicy.UsesLiveAnchor(npc.CurrentRegionID, npc.Name))
                         .GroupBy(npc => (npc.CurrentZone.ID, npc.Name, npc.EffectiveLevel,
                             CellX: npc.X / 1500, CellY: npc.Y / 1500)))
                {
                    CampMonster anchor = cluster.OrderBy(npc => npc.InternalId, StringComparer.Ordinal).First();
                    cells.Add(new($"audited-live:{cluster.Key.ID}:{cluster.Key.Name}:{cluster.Key.EffectiveLevel}:{cluster.Key.CellX}:{cluster.Key.CellY}",
                        anchor.Name, anchor.CurrentZone.Description, anchor.CurrentRegionID,
                        anchor.X, anchor.Y, anchor.Z, [anchor.EffectiveLevel], cluster.Count(),
                        anchor.CurrentZone, false, IsFrontierZone(anchor.CurrentRegionID, anchor.CurrentZone.ID)));
                }

                Dictionary<(ushort ZoneId, string Name, int CellX, int CellY), CampMonster[]> restoredGroups = snapshot
                    .Where(npc => !AutonomousAuditedCampPolicy.UsesLiveAnchor(npc.CurrentRegionID, npc.Name) &&
                                  AutonomousClassic165RestoredSpawnCatalog.Contains(npc.InternalId) &&
                                  npc.CurrentZone.IsDungeon != true && npc.CurrentZone.ZoneRegion?.IsDungeon != true)
                    .GroupBy(npc => (npc.CurrentZone.ID, npc.Name.Trim().ToLowerInvariant(),
                        npc.X / CampCellSize, npc.Y / CampCellSize))
                    .ToDictionary(group => group.Key, group => group.ToArray());
                Dictionary<(ushort ZoneId, string Name), CampMonster[]> restoredByZoneAndName = restoredGroups
                    .SelectMany(pair => pair.Value)
                    .GroupBy(npc => (npc.CurrentZone.ID, npc.Name.Trim().ToLowerInvariant()))
                    .ToDictionary(group => group.Key, group => group.ToArray());

                // These coordinates survived both period-source correlation and
                // an installed-navmesh route audit. Prefer a real representative
                // NPC over a cell average, which could fall between two walkable
                // surfaces. The ordinary live target requirement still applies.
                foreach (((ushort zoneId, string name, int cellX, int cellY), CampMonster[] members) in restoredGroups)
                {
                    CampMonster representative = members[0];
                    cells.Add(new CampCatalogCell(
                        $"classic165-restored:{zoneId}:{cellX}:{cellY}:{name}",
                        representative.Name,
                        representative.CurrentZone.Description ?? representative.CurrentZone.ZoneRegion?.Description ?? $"region {representative.CurrentRegionID}",
                        representative.CurrentRegionID,
                        representative.X, representative.Y, representative.Z,
                        members.Select(npc => npc.EffectiveLevel).OrderBy(level => level).ToArray(),
                        members.Length, representative.CurrentZone,
                        representative.CurrentZone.ZoneRegion?.IsDungeon == true || representative.CurrentZone.IsDungeon,
                        IsFrontierZone(representative.CurrentRegionID, representative.CurrentZone.ID)));
                }

                // Battleground monsters (goal 9): live clusters, offered only to bots whose level fits that
                // battleground's bracket (SelectCamp adds the region only for them).
                foreach (var cluster in snapshot.Where(npc => BattlegroundBrackets.IsBattlegroundRegion(npc.CurrentRegionID))
                             .GroupBy(npc => (npc.CurrentZone.ID, Name: npc.Name.Trim().ToLowerInvariant(),
                                 CellX: npc.X / CampCellSize, CellY: npc.Y / CampCellSize)))
                {
                    CampMonster representative = cluster.OrderBy(npc => npc.InternalId, StringComparer.Ordinal).First();
                    cells.Add(new CampCatalogCell(
                        $"battleground-live:{cluster.Key.ID}:{cluster.Key.CellX}:{cluster.Key.CellY}:{cluster.Key.Name}",
                        representative.Name, representative.CurrentZone.Description ?? $"region {representative.CurrentRegionID}",
                        representative.CurrentRegionID, representative.X, representative.Y, representative.Z,
                        cluster.Select(npc => npc.EffectiveLevel).OrderBy(level => level).ToArray(),
                        cluster.Count(), representative.CurrentZone, false, true));
                }

                foreach (AutonomousCapnBryGoalCatalog.Entry entry in AutonomousCapnBryGoalCatalog.Entries)
                {
                    if (AutonomousAuditedCampPolicy.UsesLiveAnchor(entry.RegionId, entry.Name)) continue;
                    Zone zone = WorldMgr.GetZone(entry.ZoneId);
                    if (zone?.IsDungeon == true) continue; // Audited dungeon corridors are added below.
                    if (zone?.ZoneRegion == null || zone.ZoneRegion.ID != entry.RegionId ||
                        !AutonomousCapnBryGoalCatalog.IsClassicOrShroudedIslesExpansion(zone.ZoneRegion.Expansion))
                        continue;
                    if (!liveByZoneAndName.TryGetValue((entry.ZoneId, entry.Name.Trim().ToLowerInvariant()), out CampMonster[] candidates))
                        continue;

                    int authoritativeX = zone.XOffset + entry.LocalX;
                    int authoritativeY = zone.YOffset + entry.LocalY;
                    if (restoredByZoneAndName.TryGetValue((entry.ZoneId,
                        entry.Name.Trim().ToLowerInvariant()), out CampMonster[] restoredMembers) &&
                        restoredMembers.Any(npc => DistanceSquared(npc.X, npc.Y, authoritativeX, authoritativeY) <=
                            TargetSearchRadius * TargetSearchRadius))
                        continue;
                    CampMonster[] members = candidates.Where(npc =>
                            DistanceSquared(npc.X, npc.Y, authoritativeX, authoritativeY) <= TargetSearchRadius * TargetSearchRadius)
                        .ToArray();
                    if (members.Length == 0)
                        continue;

                    // A source name/location can be period-correct while its
                    // historic level does not match any present live spawn.
                    // Advertising that absent level makes a bot arrive at a
                    // populated camp yet see zero valid targets forever.
                    int[] observedLevels = AutonomousCampLevelPolicy.ObservedAuthoredLevels(
                        entry.Levels, members.Select(npc => npc.EffectiveLevel));
                    if (observedLevels.Length == 0)
                        continue;

                    int x = authoritativeX;
                    int y = authoritativeY;
                    int z = entry.Z;
                    cells.Add(new CampCatalogCell(entry.Id, entry.Name, entry.Zone, entry.RegionId,
                        x, y, z, observedLevels, members.Length, zone,
                        zone.ZoneRegion.IsDungeon || zone.IsDungeon,
                        IsFrontierZone(entry.RegionId, entry.ZoneId)));
                }

                // CapnBry has completely empty bestiary pages for a finite set
                // of otherwise compatible Classic/SI zones (notably all
                // Hibernia SI maps). Preserve the old live-spawn behavior only
                // for those explicitly source-empty zones. A local coordinate
                // can never override a CapnBry coordinate in a covered zone.
                foreach (IGrouping<(ushort ZoneId, ushort RegionId, int CellX, int CellY, string Name, int Level), CampMonster> group in
                         liveByZoneAndName
                             .Where(pair => AutonomousCapnBryGoalCatalog.SourceEmptySupportedZoneIds.Contains(pair.Key.ZoneId))
                             .SelectMany(pair => pair.Value)
                             .Where(npc => npc.CurrentZone?.IsDungeon != true)
                             .GroupBy(npc => (npc.CurrentZone.ID, npc.CurrentRegionID,
                                 npc.X / SourceEmptyCampCellSize, npc.Y / SourceEmptyCampCellSize,
                                 npc.Name.Trim().ToLowerInvariant(), npc.EffectiveLevel)))
                {
                    CampMonster[] members = group.ToArray();
                    // Pick an actual live NPC nearest the cluster centroid.
                    // Never publish the arithmetic average as a destination:
                    // that point can be between disconnected spawn surfaces.
                    float averageX = (float)members.Average(npc => npc.X);
                    float averageY = (float)members.Average(npc => npc.Y);
                    CampMonster representative = members
                        .OrderBy(npc => Math.Abs(npc.X - averageX) + Math.Abs(npc.Y - averageY))
                        .ThenBy(npc => npc.InternalId, StringComparer.Ordinal)
                        .First();
                    bool overlapsRestoredCell = restoredGroups.Keys.Any(key =>
                        key.ZoneId == representative.CurrentZone.ID &&
                        string.Equals(key.Name, group.Key.Name, StringComparison.OrdinalIgnoreCase) &&
                        key.CellX == representative.X / CampCellSize &&
                        key.CellY == representative.Y / CampCellSize);
                    if (overlapsRestoredCell)
                        continue;
                    string id = $"capnbry-source-empty:{group.Key.ZoneId}:{group.Key.RegionId}:{group.Key.CellX}:{group.Key.CellY}:{group.Key.Name}:{group.Key.Level}";
                    cells.Add(new CampCatalogCell(id, group.Key.Name,
                        representative.CurrentZone.Description ?? representative.CurrentZone.ZoneRegion?.Description ?? $"region {group.Key.RegionId}",
                        group.Key.RegionId,
                        representative.X, representative.Y, representative.Z,
                        members.Select(npc => npc.EffectiveLevel).OrderBy(level => level).ToArray(),
                        members.Length, representative.CurrentZone,
                        representative.CurrentZone.ZoneRegion?.IsDungeon == true || representative.CurrentZone.IsDungeon,
                        IsFrontierZone(representative.CurrentRegionID, representative.CurrentZone.ID)));
                }

                AddStarterCamps(cells, snapshot);
                AddVerifiedDungeonCamps(cells, liveByZoneAndName);
                return cells.ToArray();
        }

        private static bool IsSourceEmptyCamp(string campId) =>
            !string.IsNullOrWhiteSpace(campId) &&
            campId.StartsWith("capnbry-source-empty:", StringComparison.OrdinalIgnoreCase);

        private void AbandonCamp(GameBot bot, string reason)
        {
            if (AutonomousRealmRaid.GetView(bot.Group) != null)
            {
                // A failed member route is retryable; it is not a vote to
                // destroy the expedition or select an unrelated grind task.
                ResetRouteOrderState();
                bot.StopMovingOnPath();
                bot.StopMoving();
                _expeditionRouteRetry = GameLoop.GameLoopTime + 30_000;
                Log.Warn($"REALM_EXPEDITION_ROUTE_RETRY bot={bot.Name} id={bot.DatabaseID} region={bot.CurrentRegionID} position={bot.X},{bot.Y},{bot.Z} reason={reason}");
                SetStatus(bot, "Expedition route retry", _camp?.MonsterName ?? "Rejoin expedition", reason);
                TryRegroupStrandedExpeditionMember(bot);
                return;
            }
            if (_camp != null)
            {
                // Apply the existing bounded camp cooldown to outdoor failures
                // too. Otherwise the coordinator immediately republishes the same
                // failed shared camp and all members retry it every few seconds.
                _rejectedDungeonCamps[_camp.Id] = GameLoop.GameLoopTime + 30 * 60_000;
                AutonomousBotGroupCoordinator.RejectUnreachableCamp(bot, _camp.Id, reason);
            }
            AutonomousGoalDiagnostics.End(bot,
                reason.StartsWith("No live ", StringComparison.Ordinal) ? GoalAttemptEnd.EmptyCamp :
                reason.StartsWith("Outleveled ", StringComparison.Ordinal) ? GoalAttemptEnd.Expired :
                GoalAttemptEnd.RouteFailure,
                reason);
            string oldTarget = _camp?.MonsterName ?? string.Empty;
            _camp = null;
            _campStartedTick = 0;
            _emptyCampSinceTick = 0;
            _reportedEmptySharedCampId = string.Empty;
            _patrolDestination = null;
            _pendingStableChoice = null;
            // A route failure must not immediately generate another goal from
            // the same disconnected source polygon. Empty live camps can replan
            // quickly; physical route failures get one quiet recovery window.
            _nextPlanTick = GameLoop.GameLoopTime + AutonomousRouteRecoveryPolicy.ReplanDelayMilliseconds(
                reason.StartsWith("No live ", StringComparison.Ordinal), bot.ObjectID);
            ResetRouteOrderState();
            bot.StopMovingOnPath();
            bot.StopMoving();
            if (bot.PersistentRecord != null)
                bot.PersistentRecord.CurrentCampId = string.Empty;
            SetStatus(bot, "Choosing a new live goal", "Find a reachable level-appropriate XP camp", reason, oldTarget);
        }

        private void ObserveDeaths(GameBot bot)
        {
            int deathCount = Math.Max(0, bot.PersistentRecord?.DeathCount ?? 0);
            int groupSize = Math.Max(1, (int)(bot.Group?.MemberCount ?? 1));
            ConColor naturalMaximum = NaturalMaximumTargetCon(groupSize);
            int maximumSafetySteps = (int)naturalMaximum - (int)ConColor.GREEN;

            if (_observedDeathCount < 0)
            {
                _observedDeathCount = deathCount;
                // DeathCount is a lifetime statistic, not defeats on this task.
                // Only newly observed defeats lower the current route difficulty.
                _deathDifficultySteps = 0;
                return;
            }

            if (deathCount <= _observedDeathCount)
                return;

            if (_groupDirective?.IsDynamic == true)
            {
                _observedDeathCount = deathCount;
                _lastEngagedCon = null;
                SetStatus(bot, "Regrouping after defeat", _groupDirective.SharedGoal,
                    "The party will regroup before another pull; its original task deadline keeps running", bot.PersistentRecord?.TargetName ?? string.Empty, forceSave: true);
                return;
            }

            long nowTick = GameLoop.GameLoopTime;
            _recentSoloDeathsWithoutExperience = AutonomousDeathRecoveryPolicy.NextNoExperienceDeathStreak(
                _recentSoloDeathsWithoutExperience, _lastSoloDeathTick, nowTick,
                bot.Level > _levelAtLastSoloDeath || bot.Experience > _experienceAtLastSoloDeath);
            _lastSoloDeathTick = nowTick;
            _experienceAtLastSoloDeath = bot.Experience;
            _levelAtLastSoloDeath = bot.Level;
            _soloDeathRecoveryUntilTick = nowTick +
                AutonomousDeathRecoveryPolicy.RetryDelayMilliseconds(_recentSoloDeathsWithoutExperience);
            _recoverAfterSoloDeath = true;

            ConColor failedCon = _lastEngagedCon ?? MaximumTargetCon(groupSize);
            ConColor saferCon = (ConColor)Math.Max((int)ConColor.GREEN, (int)failedCon - 1);
            int requiredSteps = (int)naturalMaximum - (int)saferCon;
            _deathDifficultySteps = Math.Clamp(
                Math.Max(_deathDifficultySteps + deathCount - _observedDeathCount, requiredSteps),
                0,
                maximumSafetySteps);
            _observedDeathCount = deathCount;
            _lastEngagedCon = null;

            string failedTarget = _camp?.MonsterName ?? bot.PersistentRecord?.TargetName ?? "the previous target";
            AutonomousGoalDiagnostics.End(bot, GoalAttemptEnd.Defeated, "Solo defeat caused a safer camp replan");
            _lastFailedCampId = _camp?.Id ?? bot.PersistentRecord?.CurrentCampId ?? string.Empty;
            _lastFailedTargetName = failedTarget;
            if (!string.IsNullOrWhiteSpace(_lastFailedCampId))
                _recentFailedSoloCamps[_lastFailedCampId] = nowTick + AutonomousDeathRecoveryPolicy.FailureMemoryMilliseconds;
            if (AutonomousCampDangerBench.RecordDeath(_lastFailedCampId, bot.DatabaseID) is TimeSpan bench)
                Log.Warn($"AUTONOMOUS_CAMP_DANGER_BENCH camp=\"{_lastFailedCampId}\" target=\"{failedTarget}\" " +
                         $"bots={AutonomousCampDangerBench.DistinctBotsToBench} hours={bench.TotalHours:0}");
            if (_recentSoloDeathsWithoutExperience >= 2 && _camp != null &&
                !string.IsNullOrWhiteSpace(_camp.MonsterName))
                _recentFailedSoloTargets[_camp.MonsterName] = nowTick + AutonomousDeathRecoveryPolicy.FailureMemoryMilliseconds;
            _camp = null;
            _campStartedTick = 0;
            _emptyCampSinceTick = 0;
            _patrolDestination = null;
            _nextPlanTick = GameLoop.GameLoopTime + 2_500 + bot.ObjectID % 1_500;
            if (bot.PersistentRecord != null)
                bot.PersistentRecord.CurrentCampId = string.Empty;
            Log.Info($"AUTONOMOUS_DEATH_ROUTE_REPLAN bot={bot.Name} id={bot.DatabaseID} " +
                     $"level={bot.Level} realm={GlobalConstants.RealmToName(bot.Realm)} class=\"{bot.ClassName}\" deaths={deathCount} " +
                     $"failed_target=\"{failedTarget}\" new_max_con={MaximumTargetCon(groupSize)} " +
                     $"no_xp_death_streak={_recentSoloDeathsWithoutExperience} " +
                     $"recovery_wait_ms={Math.Max(0, _soloDeathRecoveryUntilTick - nowTick)} " +
                     $"region={bot.CurrentRegionID} position={bot.X},{bot.Y},{bot.Z}");
            SetStatus(
                bot,
                "Recovering from defeat",
                "Find a safer XP-bearing grind camp",
                $"Defeat against {failedTarget} lowered the target ceiling to {MaximumTargetCon(groupSize).ToString().ToLowerInvariant()}",
                failedTarget,
                forceSave: true);
        }

        private static ConColor NaturalMaximumTargetCon(int groupSize) => groupSize switch
        {
            >= 6 => ConColor.PURPLE,
            >= 4 => ConColor.RED,
            >= 2 => ConColor.ORANGE,
            _ => ConColor.YELLOW,
        };

        private ConColor MaximumTargetCon(int groupSize) =>
            (ConColor)Math.Max(
                (int)ConColor.GREEN,
                (int)NaturalMaximumTargetCon(groupSize) - Math.Max(_deathDifficultySteps, _groupDirective?.WipePenalty ?? 0));

        private bool HandleStableTravel(GameBot bot)
        {
            if (!bot.IsOnStableMasterRoute)
                return false;
            bot.MaintainStableMasterRoute();
            if (bot.IsMovingOnPath || bot.CurrentPathPoint != null)
            {
                SetStatus(bot, "Riding a stablemaster horse route", GoalText(),
                    $"Traveling toward {bot.StableRouteDestination}", _camp?.MonsterName ?? string.Empty, bot.StableRouteDestination);
                return true;
            }
            if (!bot.TryCompleteStableMasterRouteAfterArrival())
            {
                SetStatus(bot, "Riding a stablemaster horse route", GoalText(),
                    $"The authoritative ticket route is recovering toward {bot.StableRouteDestination}",
                    _camp?.MonsterName ?? string.Empty, bot.StableRouteDestination);
                return true;
            }
            ResetRouteOrderState();
            _nextStableCheckTick = 0;
            return false;
        }

        private static AutonomousServiceApproachStore.Key ServiceApproachKey(GameNPC npc, int radius, bool clearSight,
            AutonomousServiceApproachStore.Method method) =>
            new(AutonomousServiceReachability.Key(npc), npc.X, npc.Y, npc.Z, radius, clearSight, method);

        private bool VerifiedApproachMatches(Vector3 rawTarget, Zone zone, int radius) =>
            _verifiedApproachPoint.HasValue && _verifiedApproachTarget.HasValue &&
            _verifiedApproachZone == zone && _verifiedApproachRadius == radius &&
            Vector3.DistanceSquared(_verifiedApproachTarget.Value, rawTarget) <= 16 * 16;

        private void SetVerifiedApproach(Vector3 rawTarget, Vector3 point, Zone zone, int radius)
        {
            _verifiedApproachTarget = rawTarget;
            _verifiedApproachPoint = point;
            _verifiedApproachZone = zone;
            _verifiedApproachRadius = radius;
        }

        private bool TryRecallServiceApproach(GameBot bot, GameNPC npc, Vector3 rawTarget, Zone zone, int radius,
            bool clearSight, AutonomousServiceApproachStore.Method method, out Vector3 point) =>
            TryRecallServiceApproach(bot, npc, ServiceApproachKey(npc, radius, clearSight, method), rawTarget, zone, radius, out point);

        private bool TryRecallServiceApproach(GameBot bot, GameNPC npc, AutonomousServiceApproachStore.Key key,
            Vector3 rawTarget, Zone zone, int radius, out Vector3 point)
        {
            point = default;
            if (_routeInterruptedByCombat || bot == null || npc == null || zone == null ||
                bot.CurrentRegionID != npc.CurrentRegionID || bot.CurrentZone != zone)
                return false;
            if (VerifiedApproachMatches(rawTarget, zone, radius))
            {
                point = _verifiedApproachPoint.Value;
                return true;
            }
            if (!AutonomousServiceApproachStore.TryGet(key, out point))
                return false;
            SetVerifiedApproach(rawTarget, point, zone, radius);
            return true;
        }

        private void RememberServiceApproach(GameNPC npc, Zone zone, int radius, bool clearSight,
            AutonomousServiceApproachStore.Method method, Vector3 point)
        {
            if (npc == null || zone == null) return;
            AutonomousServiceApproachStore.Remember(ServiceApproachKey(npc, radius, clearSight, method), zone, point);
        }

        private bool TryResolveTrainerApproach(GameBot bot, GameTrainer trainer, out Vector3 point)
        {
            Vector3 rawTarget = new(trainer.X, trainer.Y, trainer.Z);
            Zone zone = trainer.CurrentZone;
            var key = AutonomousServiceApproachStore.TrainerKey(
                AutonomousServiceReachability.Key(trainer), trainer.X, trainer.Y, trainer.Z);
            if (TryRecallServiceApproach(bot, trainer, key, rawTarget, zone, 280, out point))
                return true;
            if (!TryResolveConnectedApproach(bot, rawTarget, 280, out point))
                return false;
            if (zone != null && VerifiedApproachMatches(rawTarget, zone, 280))
                AutonomousServiceApproachStore.Remember(key, zone, _verifiedApproachPoint.Value);
            return true;
        }

        private bool TryResolveConnectedApproach(
            GameBot bot,
            Vector3 rawTarget,
            int arrivalRadius,
            out Vector3 approach,
            Func<Vector3, bool> preferredCandidate = null,
            Func<Vector3, bool> requiredCandidate = null,
            [System.Runtime.CompilerServices.CallerMemberName] string caller = null)
        {
            string previousScope = NavQueryProfile.Enter("ConnectedApproach<-" + caller);
            try { return TryResolveConnectedApproachCore(bot, rawTarget, arrivalRadius, out approach, preferredCandidate, requiredCandidate); }
            finally { NavQueryProfile.Leave(previousScope); }
        }

        private bool TryResolveConnectedApproachCore(
            GameBot bot,
            Vector3 rawTarget,
            int arrivalRadius,
            out Vector3 approach,
            Func<Vector3, bool> preferredCandidate,
            Func<Vector3, bool> requiredCandidate)
        {
            approach = rawTarget;
            Region region = bot.CurrentRegion;
            Zone currentZone = bot.CurrentZone;
            Zone targetZone = region?.GetZone((int)rawTarget.X, (int)rawTarget.Y);
            if (region == null || currentZone == null || targetZone == null)
                return false;
            if (currentZone != targetZone)
                return true; // IssuePath validates and retains a connected zone itinerary.

            IPathfindingMgr nav = PathfindingProvider.Instance;
            if (!nav.IsAvailable || !nav.HasNavmesh(currentZone))
                return true; // Preserve the legacy mover where no Detour mesh exists.
            TryRepairNavigationFloor(bot);
            if (_routeInterruptedByCombat)
            {
                _verifiedApproachTarget = null;
                _verifiedApproachPoint = null;
                _verifiedApproachZone = null;
                _verifiedApproachRadius = 0;
            }
            if (_verifiedApproachPoint.HasValue && _verifiedApproachTarget.HasValue &&
                _verifiedApproachZone == currentZone &&
                _verifiedApproachRadius == arrivalRadius &&
                Vector3.DistanceSquared(_verifiedApproachTarget.Value, rawTarget) <= 16 * 16)
            {
                approach = _verifiedApproachPoint.Value;
                return true;
            }

            Vector3 from = new(bot.X, bot.Y, bot.Z);
            long now = GameLoop.GameLoopTime;
            if (!_routeInterruptedByCombat && now < _failedApproachUntilTick &&
                _failedApproachTarget.HasValue && _failedApproachZone == currentZone &&
                _failedApproachRadius == arrivalRadius &&
                Vector3.DistanceSquared(_failedApproachTarget.Value, rawTarget) <= 16 * 16 &&
                Vector3.DistanceSquared(_failedApproachFrom, from) <= 16 * 16)
            {
                approach = rawTarget;
                return false;
            }

            int searchRadius = arrivalRadius == ZonePointArrivalRadius ? arrivalRadius - 16 : arrivalRadius;
            // A preferred-candidate rule is tried first; without a match the
            // unfiltered search runs exactly as before.
            // A required filter is never given up (the preferred one is): the service approach must be within reach in 3D.
            Func<Vector3, bool> Combine(Func<Vector3, bool> filter) => requiredCandidate == null ? filter :
                filter == null ? requiredCandidate : point => requiredCandidate(point) && filter(point);
            bool Resolve(Func<Vector3, bool> filter, out Vector3 point)
            {
                Func<Vector3, bool> combined = Combine(filter);
                return AutonomousZonePointApproach.TryResolve(nav, currentZone, from, rawTarget, searchRadius, out point, combined) ||
                       searchRadius != arrivalRadius && AutonomousZonePointApproach.TryResolve(nav, currentZone,
                           from, rawTarget, arrivalRadius, out point, combined);
            }
            if (!(preferredCandidate != null && Resolve(preferredCandidate, out approach)) &&
                !Resolve(null, out approach))
            {
                _failedApproachTarget = rawTarget;
                _failedApproachFrom = from;
                _failedApproachZone = currentZone;
                _failedApproachRadius = arrivalRadius;
                _failedApproachUntilTick = now + 3_000;
                return false;
            }
            _failedApproachTarget = null;

            _verifiedApproachTarget = rawTarget;
            _verifiedApproachPoint = approach;
            _verifiedApproachZone = currentZone;
            _verifiedApproachRadius = arrivalRadius;
            return true;
        }

        private void RejectTrainerAnchor(GameBot bot, GameTrainer trainer, string reason)
        {
            if (trainer != null)
                _failedTrainerAnchors[trainer] = GameLoop.GameLoopTime + 30 * 60_000;
            _trainingTrainer = null;
            _nextTrainingDecisionTick = GameLoop.GameLoopTime + 60_000;
            ResetRouteOrderState();
            SetStatus(bot, "Postponing class training", "Resume ordinary progression",
                reason + "; another trainer may be selected at the next maintenance opportunity");
        }

        private bool IsStableSourceQuarantined(GameBot bot)
        {
            return _stableSourceQuarantine.IsActive(bot.CurrentRegionID, bot.CurrentZone?.ID ?? 0,
                new(bot.X, bot.Y, bot.Z));
        }

        private Vector3 _boardingProgressPosition;
        private long _boardingProgressTick;

        private long _meetupBoardingStartedTick;

        private bool HandleRealmRaidStableTravel(GameBot bot)
        {
            if (!RealmRaidStableTravel.TryOrder(bot, GameLoop.GameLoopTime, out var order, out string failure))
            {
                if (failure != null)
                {
                    _nextStableCheckTick = GameLoop.GameLoopTime + 120_000;
                    ResetRouteOrderState();
                    Log.Warn($"GROUP_STABLE_TRAVEL_CANCEL bot=\"{bot.Name}\" reason=\"{failure}\"");
                }
                return false;
            }
            if (order.Action == RealmRaidStableTravel.Action.Walk)
            {
                if (!IssuePath(bot, order.Position, preciseArrival: true))
                {
                    RealmRaidStableTravel.Cancel(bot.Group);
                    _nextStableCheckTick = GameLoop.GameLoopTime + 120_000;
                    Log.Warn($"GROUP_STABLE_TRAVEL_CANCEL bot=\"{bot.Name}\" reason=\"No connected ticket formation approach\"");
                    return false;
                }
            }
            else if (order.Action == RealmRaidStableTravel.Action.Wait)
            {
                bot.StopMovingOnPath();
                bot.StopMoving();
            }
            else
            {
                var stable = order.Choice;
                long price = Math.Max(0, stable.Ticket.Price);
                bool valid = stable.Master.ObjectState == GameObject.eObjectState.Active &&
                    stable.Master.CurrentRegion == bot.CurrentRegion &&
                    bot.IsWithinRadius(stable.InteractionPoint, stable.Master.InteractDistance);
                bool paid = valid && (price == 0 || AutonomousBotEconomy.TrySpend(bot.DatabaseID, price));
                bool boarded = false;
                try
                {
                    if (paid)
                        boarded = bot.BeginStableMasterRoute(stable.DestinationName, TimeSpan.FromSeconds(stable.RideSeconds),
                            AutonomousStableRoutePlanner.CloneRoute(stable.Route), stable.Ticket);
                }
                finally
                {
                    if (paid && !boarded && price > 0) AutonomousBotEconomy.AddMoney(bot.DatabaseID, price);
                    RealmRaidStableTravel.Boarded(bot, boarded, GameLoop.GameLoopTime);
                }
                if (!boarded)
                {
                    _nextStableCheckTick = GameLoop.GameLoopTime + 120_000;
                    Log.Warn($"GROUP_STABLE_TRAVEL_CANCEL bot=\"{bot.Name}\" reason=\"Ticket could not be purchased or boarded\"");
                    return false;
                }
            }
            SetStatus(bot, "Group stable transport", GoalText(),
                order.Action == RealmRaidStableTravel.Action.Board ? "Boarding the party's real ticket route" :
                order.Action == RealmRaidStableTravel.Action.Walk ? "Taking a spaced party transport position" :
                "Waiting for all party members before continuing", _camp?.MonsterName ?? string.Empty, order.Choice.DestinationName);
            return true;
        }

        private bool TryBeginFasterStableRoute(GameBot bot, Vector3 waypoint, string destinationName,
            Vector3? connectedPortal = null)
        {
            _connectedPortalRideSearchFoundNoChoice = false;
            // Town teleporters first: taken only when clearly faster than walking and any horse for
            // the same goal (assembled parties, raid parties and warbands go together via their leader).
            if (!connectedPortal.HasValue && TryTownTeleport(bot, bot.CurrentRegionID, waypoint,
                    Vector3.Distance(new(bot.X, bot.Y, bot.Z), waypoint) / Math.Max(150, (int)bot.MaxSpeed)))
                return true;
            var expedition = AutonomousRealmRaid.GetTravelView(bot);
            bool independentExpeditionTravel = expedition != null && (expedition.Muster ||
                _groupDirective?.Leader == null || !_groupDirective.Leader.IsAlive ||
                _groupDirective.Leader.CurrentRegionID != bot.CurrentRegionID || bot.GetDistanceTo(_groupDirective.Leader) > 1800 ||
                bot.Group.MemberCount < 8);
            bool meetup = _groupDirective?.ObjectiveKind == eAutonomousObjectiveKind.GroupPve &&
                AutonomousBotGroupCoordinator.IsAssemblyPhase(_groupDirective.Phase);
            if (!AutonomousStableRoutePlanner.MayPlanMeetupHorse(meetup,
                    _groupDirective?.GroupId, _meetupHorseFailedGroupId))
                return false;
            if (AutonomousStableRoutePlanner.FinishMeetupOnFoot(meetup,
                    Vector3.DistanceSquared(new(bot.X, bot.Y, bot.Z), waypoint)))
            {
                // Finish the local formation approach on foot. A cached horse
                // plan must not carry an almost-present member away again.
                _pendingStableChoice = null;
                return false;
            }
            // Owner 2026-11-25: a formed group travels on one ticket. Only the leader chooses the route; the whole
            // party gathers at the stablemaster, boards the same ticket and waits for everyone on arrival. The
            // initial rendezvous may still use individual rides (the meetup code above).
            if (_groupDirective?.IsDynamic == true &&
                !AutonomousBotGroupCoordinator.IsAssemblyPhase(_groupDirective.Phase) &&
                bot.CurrentZone?.IsDungeon != true && !independentExpeditionTravel)
            {
                // A member never boards alone: the leader owns the shared ticket.
                if (_groupDirective.Leader != bot)
                    return false;
                if (GameLoop.GameLoopTime < _nextStableCheckTick || IsStableSourceQuarantined(bot))
                    return false;
                _nextStableCheckTick = GameLoop.GameLoopTime + 30_000;
                var choice = AutonomousStableRoutePlanner.FindBest(bot, waypoint);
                if (RealmRaidStableTravel.TryStart(bot, choice, GameLoop.GameLoopTime))
                    return HandleRealmRaidStableTravel(bot);
                return false;
            }
            if (GameRelic.IsPlayerCarryingRelic(bot))
                return false;
            if (bot.CurrentRegion == null)
                return false;
            if (IsStableSourceQuarantined(bot))
                return false;

            bool waypointChanged = Vector3.DistanceSquared(_pendingStableWaypoint, waypoint) > 500 * 500;
            bool pendingInvalid = _pendingStableChoice != null &&
                                  (_pendingStableChoice.Master.ObjectState is not GameObject.eObjectState.Active ||
                                   _pendingStableChoice.Master.CurrentRegion != bot.CurrentRegion || waypointChanged ||
                                   _pendingStablePortalRide != connectedPortal.HasValue);
            if (pendingInvalid)
                _pendingStableChoice = null;

            if (_pendingStableChoice == null)
            {
                if (GameLoop.GameLoopTime < _nextStableCheckTick)
                    return false;
                foreach (GameStableMaster expired in _failedBoardingMasters
                             .Where(pair => pair.Value <= GameLoop.GameLoopTime).Select(pair => pair.Key).ToArray())
                    _failedBoardingMasters.Remove(expired);
                IReadOnlySet<GameStableMaster> excluded = _failedBoardingMasters.Count == 0
                    ? null : _failedBoardingMasters.Keys.ToHashSet();
                if (connectedPortal.HasValue)
                {
                    _pendingStableChoice = AutonomousStableRoutePlanner.FindDirectRideToConnectedPortal(
                        bot, connectedPortal.Value, ZonePointArrivalRadius - 16, excluded);
                    _connectedPortalRideSearchFoundNoChoice = _pendingStableChoice == null;
                }
                else
                    _pendingStableChoice = AutonomousStableRoutePlanner.FindBest(bot, waypoint, excluded,
                        expedition == null && _groupDirective?.ObjectiveKind == eAutonomousObjectiveKind.GroupPve &&
                        AutonomousBotGroupCoordinator.IsAssemblyPhase(_groupDirective.Phase));
                _pendingStablePortalRide = connectedPortal.HasValue;
                _pendingStableWaypoint = waypoint;
                _boardingProgressPosition = new(bot.X, bot.Y, bot.Z);
                _boardingProgressTick = GameLoop.GameLoopTime;
                _meetupBoardingStartedTick = GameLoop.GameLoopTime;
                if (_pendingStableChoice == null)
                {
                    _nextStableCheckTick = GameLoop.GameLoopTime + 20_000 + bot.ObjectID % 5_000;
                    return false;
                }
            }

            AutonomousStableRoutePlanner.Choice stable = _pendingStableChoice;
            if (AutonomousStableRoutePlanner.MeetupBoardingExpired(meetup && expedition == null, _meetupBoardingStartedTick, GameLoop.GameLoopTime, _boardingProgressTick))
            {
                RejectPendingBoarding(bot, "Meetup boarding stopped progressing or reached its five-minute limit; continuing toward the same rendezvous");
                ResetRouteOrderState();
                return false;
            }
            Vector3 boardingActor = new(bot.X, bot.Y, bot.Z);
            if (Vector3.DistanceSquared(boardingActor, _boardingProgressPosition) >= 64 * 64)
            {
                _boardingProgressPosition = boardingActor;
                _boardingProgressTick = GameLoop.GameLoopTime;
            }
            else if (GameLoop.GameLoopTime - _boardingProgressTick >= 90_000)
            {
                RejectPendingBoarding(bot, "No boarding-approach progress for ninety seconds; retaining the destination and trying another route");
                ResetRouteOrderState();
                return false;
            }
            if (!bot.IsWithinRadius(stable.BoardingPoint, AutonomousStableRoutePlanner.BoardingArrivalRadius))
            {
                // Boarding uses a narrow 3-D check, tighter than ordinary
                // travel arrival (48 horizontal / 96 vertical). Finish the
                // validated approach instead of stopping outside boarding range. A bot already walking elsewhere turns
                // for the horse at once (a moving bot kept its old order, as on teleporter trips).
                if (!IssuePath(bot, stable.BoardingPoint, preciseArrival: true, retargetWhileMoving: true))
                {
                    RejectPendingBoarding(bot, "No connected route to this horse; continuing toward the destination");
                    return false;
                }
                SetStatus(bot, $"Approaching {stable.Master.Name}'s horse", GoalText(),
                    $"Walking to the real starting point for {stable.Ticket.Name}", _camp?.MonsterName ?? string.Empty, stable.Master.Name);
                return true;
            }

            // Use the validated service surface, not stale imported NPC height.
            // Horizontal proximity/range and a local mesh corridor are preserved.
            if (!bot.IsWithinRadius(stable.InteractionPoint, stable.Master.InteractDistance))
            {
                RejectPendingBoarding(bot, "Horse origin is outside the master's interaction range");
                return false;
            }

            long price = Math.Max(0, stable.Ticket.Price);
            if (price > 0 && !AutonomousBotEconomy.TrySpend(bot.DatabaseID, price))
            {
                _pendingStableChoice = null;
                _nextStableCheckTick = GameLoop.GameLoopTime + 20_000;
                return false;
            }

            bot.StopMovingOnPath();
            bot.StopMoving();
            if (!bot.BeginStableMasterRoute(stable.DestinationName, TimeSpan.FromSeconds(stable.RideSeconds), stable.Route, stable.Ticket))
            {
                if (price > 0)
                    AutonomousBotEconomy.AddMoney(bot.DatabaseID, price);
                _pendingStableChoice = null;
                return false;
            }
            _stableSourceQuarantine.Clear();
            _pendingStableChoice = null;
            SetStatus(bot, "Boarding a stablemaster horse", GoalText(),
                price > 0
                    ? $"Paid {price:N0} copper for {stable.Ticket.Name}; {stable.PlannedHops} planned leg(s)"
                    : $"Boarded free {stable.Ticket.Name}; {stable.PlannedHops} planned leg(s)",
                _camp?.MonsterName ?? string.Empty, stable.DestinationName, true);
            return true;
        }

        // Diagnostics for AUTONOMOUS_ROUTE_RECOVERY (2026-11-08): who ordered the route whose leg failed.
        private string _lastIssuePathCaller = string.Empty;

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> IssuePathScopes = new();

        // Diagnostics only (2026-11-09): the corridor checks of a route order were credited to nobody ("(unnamed)") in 60% of the long
        // turns; they now carry the name of the code that ordered the route (corridorBy=IssuePath<-Caller).
        private bool IssuePath(GameBot bot, Vector3 destination, Vector3? validatedContinuation = null,
            bool preciseArrival = false, bool retargetWhileMoving = false,
            [System.Runtime.CompilerServices.CallerMemberName] string caller = "")
        {
            string previousScope = NavQueryProfile.Enter(IssuePathScopes.GetOrAdd(caller, name => "IssuePath<-" + name));
            try { return IssuePathCore(bot, destination, validatedContinuation, preciseArrival, retargetWhileMoving, caller); }
            finally { NavQueryProfile.Leave(previousScope); }
        }

        private bool IssuePathCore(GameBot bot, Vector3 destination, Vector3? validatedContinuation,
            bool preciseArrival, bool retargetWhileMoving, string caller)
        {
            _lastIssuePathCaller = caller;
            // A route order replaces the party formation follow (it resumes on the next follow turn).
            AutonomousGroupFormationFollow.Release(bot);
            TryRepairNavigationFloor(bot);
            if (AutonomousRvrTravel.TraverseFriendlyDoor(bot, destination))
            {
                bot.ForcePathReplot();
                _nextMoveOrderTick = 0;
                return true;
            }
            Vector3 current = new(bot.X, bot.Y, bot.Z);
            // A handful of real portal, formation, and dungeon points report a
            // final PathFound/PartialPath callback after the actor is already at
            // the endpoint. Treat physical arrival as success before consuming
            // that stale failure; otherwise the controller side-steps away from
            // a valid point and can eventually reject the whole objective.
            if (IsRouteDestinationReached(current, destination, preciseArrival))
            {
                bot.TryConsumeAutonomousPathFailure(out _, out _);
                bot.StopMovingOnPath();
                bot.StopMoving();
                ResetRouteOrderState();
                return true;
            }
            if (GuardDungeonTravel(bot, destination)) return false;
            _restingCamp = null;
            bot.WakeRecoveryRest();
            long now = GameLoop.GameLoopTime;
            Vector3? previousDestination = _issuedRouteDestination;
            bool destinationChanged = !_issuedRouteDestination.HasValue ||
                                      Vector3.DistanceSquared(_issuedRouteDestination.Value, destination) > 96 * 96;
            // Arrival is distinct from a failed/repeated movement order. Only a
            // real completed segment releases the retry gate early.
            if (bot.movementComponent is NpcMovementComponent movement && movement.ConsumeAutonomousTravelArrival())
                _nextMoveOrderTick = 0;
            if (destinationChanged)
            {
                _issuedRouteDestination = destination;
                _resolvedBoundaryStep = null;
                _resolvedBoundaryZone = null;
                _routeRecoveryWaypoint = null;
                _nextMoveOrderTick = 0;
                _lastRoutePosition = current;
                _lastRouteProgressTick = now;
                _routeStallReplans = 0;
                _routeRecoveryBaselineDistance = -1f;
                ResetNudgeSequence();
            }

            // The nudge sequence is self-contained: it starts only in the terminal gap and is advanced by this timer,
            // so a micro-moving bot cannot keep the stall clock fresh and postpone the next attempt for ever.
            if (_nudgeActive && now >= _nudgeNextTick && TryEscalateNudge(bot, current, destination))
                return true;

            if (_routeInterruptedByCombat)
            {
                _routeInterruptedByCombat = false;
                _verifiedApproachTarget = null;
                _verifiedApproachPoint = null;
                _verifiedApproachZone = null;
                _verifiedApproachRadius = 0;
                _routeRecoveryWaypoint = null;
                _nextMoveOrderTick = 0;
                _lastRoutePosition = current;
                _lastRouteProgressTick = now;
                bot.ForcePathReplot();
            }

            if (bot.TryConsumeAutonomousPathFailure(out PathfindingStatus failureStatus, out Vector3 failedDestination) &&
                AutonomousRouteRecoveryPolicy.AppliesToCurrentDestination(destinationChanged, failedDestination, destination))
            {
                _verifiedApproachTarget = null;
                _verifiedApproachPoint = null;
                _verifiedApproachZone = null;
                _verifiedApproachRadius = 0;
                if (AutonomousRouteRecoveryPolicy.CanContinuePartial(failureStatus, _pathSegmentOrigin, current))
                {
                    _pathSegmentOrigin = current;
                    bot.ForcePathReplot();
                    bot.PathTo(failedDestination, bot.MaxSpeed);
                    _nextMoveOrderTick = now + 1_500;
                    return true;
                }
                if (!TryBeginLocalRouteRecovery(bot, current, destination, failureStatus, failedDestination))
                    return false;
                return true;
            }

            if (_routeRecoveryWaypoint.HasValue)
            {
                Vector3 recovery = _routeRecoveryWaypoint.Value;
                if (Vector3.DistanceSquared(current, recovery) <= _routeRecoveryArrivalRadius * _routeRecoveryArrivalRadius)
                {
                    _routeRecoveryWaypoint = null;
                    _nextMoveOrderTick = 0;
                    _lastRoutePosition = current;
                    _lastRouteProgressTick = now;
                    bot.ForcePathReplot();
                }
                else
                {
                    // One order owns the detour until it arrives or explicitly
                    // reports a path failure. Do not pulse PathTo every AI turn.
                    if (AutonomousRouteRecoveryPolicy.ShouldRetainMovementOrder(bot.IsMoving, now, _nextMoveOrderTick))
                        return true;
                    bot.ForcePathReplot();
                    _pathSegmentOrigin = current;
                    bot.PathTo(recovery, bot.MaxSpeed);
                    _nextMoveOrderTick = now + 1_500;
                    return true;
                }
            }

            if (_lastRouteProgressTick == 0 || Vector3.DistanceSquared(current, _lastRoutePosition) >= 96 * 96)
            {
                _lastRoutePosition = current;
                _lastRouteProgressTick = now;
                if (_routeStallReplans > 0 && _routeRecoveryBaselineDistance >= 0)
                {
                    float currentDistance = Vector2.Distance(
                        new(current.X, current.Y), new(destination.X, destination.Y));
                    if (AutonomousRouteRecoveryPolicy.HasMeaningfulForwardProgress(
                            _routeRecoveryBaselineDistance, currentDistance))
                    {
                        _routeStallReplans = 0;
                        _routeRecoveryBaselineDistance = -1f;
                        // A bot that edges forward and sticks again inside the same
                        // small pocket has not escaped it. Keep the repeated-failure
                        // count until it actually leaves, or the safe relocation never
                        // triggers (10 bots at Druim Ligen looped ~60 times each).
                        if (AutonomousRouteRecoveryPolicy.HasLeftFailurePocket(
                                _lastTerminalRouteFailureRegion, bot.CurrentRegionID,
                                _lastTerminalRouteFailurePosition, current))
                            ResetRepeatedRouteFailures();
                    }
                }
            }
            else if (AutonomousRouteRecoveryPolicy.ShouldRecoverActiveRouteStall(
                         _lastRouteProgressTick, now, RouteStallReplotMilliseconds))
            {
                // Collision normally changes IsMoving to false. Requiring it
                // here made a fully stopped actor reissue the identical order
                // forever. Arrival and combat holds were handled above, so this
                // is still an active-route stall and uses the existing bounded
                // side-step/same-service recovery before resuming the goal.
                TraceRouteStall(bot, current, destination, now);
                if (!TryBeginLocalRouteRecovery(bot, current, destination,
                        PathfindingStatus.NoPathFound, destination))
                    return false;
                return true;
            }

            // A live path is continuous inside NpcMovementComponent. The AI is
            // not a metronome for walking and must not replace the same order.
            // A follower chasing a moving formation spot is the exception: its
            // destination moved, so it heads for the new spot right away instead of
            // finishing the walk to the old one and stopping there first.
            // A destination far from the one being walked to also turns a moving bot at once: finishing the old walk
            // first sent bots away from a teleporter, stopped armies at every march waypoint and walked travellers to a
            // zone connection they no longer used (run 22: 322 such kept orders in five minutes, by many callers).
            bool farRetarget = destinationChanged && previousDestination is { } old &&
                Vector3.DistanceSquared(old, destination) > RetargetDistance * RetargetDistance;
            if (!((retargetWhileMoving || farRetarget) && destinationChanged) &&
                AutonomousRouteRecoveryPolicy.ShouldRetainMovementOrder(bot.IsMoving, now, _nextMoveOrderTick))
            {
                if (destinationChanged && bot.IsMoving && previousDestination is { } kept &&
                    Vector3.DistanceSquared(kept, destination) > KeptOrderReportDistance * KeptOrderReportDistance)
                    NoteKeptOrder(caller, now);
                return true;
            }
            _nextMoveOrderTick = now + 1_500;

            Zone currentZone = bot.CurrentZone;
            Zone destinationZone = bot.CurrentRegion?.GetZone((int)destination.X, (int)destination.Y);
            if (currentZone == null || destinationZone == null)
            {
                AbandonCamp(bot, "The selected route ends outside a legal zone");
                return false;
            }

            if (destinationZone != currentZone)
            {
                if (!_resolvedBoundaryStep.HasValue || _resolvedBoundaryZone != currentZone)
                {
                    IPathfindingMgr nav = PathfindingProvider.Instance;
                    AutonomousZoneItinerary.ZoneStepBudget stepBudget = new();
                    if (!AutonomousZoneItinerary.TryNextStep(bot.CurrentRegion, currentZone, destinationZone,
                            current, destination, nav, out var resolved,
                            zone => AutonomousRealmBoundary.Allows(bot.Realm, bot.CurrentRegionID, zone.ID),
                            budget: stepBudget))
                    {
                        if (stepBudget.Deferred)
                        {
                            // The border search is only partly done. Keep the order and retry on the
                            // next AI turn; the corridor proofs already made are cached, so the rest
                            // of the search resumes without blocking this game tick. A planning bot
                            // may think only every 5-12 s, so wake it at 500 ms while it plans: short
                            // slices still finish in tens of seconds, and several bots planning at
                            // once stay below the AI budget instead of filling every tick.
                            _nextMoveOrderTick = now + 250;
                            _lastRoutePosition = current;
                            _lastRouteProgressTick = now;
                            if (bot.Brain is BotBrain planningBrain) planningBrain.ThinkInterval = 500;
                            return true;
                        }
                        if (TryPlanCapitalTransit(bot, destination))
                            return HandleCapitalTransit(bot);
                        // Four live-audited Hibernian source components have no
                        // safe seam despite valid destinations. Only those exact
                        // pockets may use a mesh-proven escape; everyone else
                        // retains ordinary rejection and cooldown behavior.
                        if (TryEscapeTerminalRoutePocket(bot, current, "NoSafeZoneSeam", destination))
                            return true;
                        RejectPendingBoarding(bot, "No safe connected zone seam on the approach");
                        AbandonCamp(bot, "No safe connected zone seam on the selected route");
                        return false;
                    }
                    long seamNow = GameLoop.GameLoopTime;
                    if (_lastSeamStep is { } lastSeam && seamNow - _lastSeamStepTick < 5 * 60_000 &&
                        Vector3.DistanceSquared(_lastSeamGoal, destination) < 500f * 500f &&
                        AutonomousZoneBoundaryRouting.IsReversal(lastSeam, resolved))
                        _seamReversals++;
                    else
                        _seamReversals = 0;
                    _lastSeamStep = resolved;
                    _lastSeamGoal = destination;
                    _lastSeamStepTick = seamNow;
                    if (_seamReversals >= MaximumSeamReversals)
                    {
                        // Each zone sends the bot back to the other: it stands on ground that joins neither zone's main ground.
                        // The planner never fails here, so the failure paths below never ran; take them now.
                        _seamReversals = 0;
                        _lastSeamStep = null;
                        _resolvedBoundaryStep = null;
                        _resolvedBoundaryZone = null;
                        Log.Warn($"AUTONOMOUS_ZONE_SEAM_CYCLE bot={bot.Name} id={bot.DatabaseID} level={bot.Level} " +
                                 $"realm={GlobalConstants.RealmToName(bot.Realm)} region={bot.CurrentRegionID} zone={currentZone.ID} " +
                                 $"position={bot.X},{bot.Y},{bot.Z} goalZone={destinationZone.ID} goal={(int)destination.X},{(int)destination.Y},{(int)destination.Z} " +
                                 $"step={(int)resolved.Inside.X},{(int)resolved.Inside.Y}>{(int)resolved.Outside.X},{(int)resolved.Outside.Y} " +
                                 $"activity=\"{bot.PersistentRecord?.Activity}\"");
                        if (TryPlanCapitalTransit(bot, destination))
                            return HandleCapitalTransit(bot);
                        if (TryEscapeTerminalRoutePocket(bot, current, "ZoneSeamCycle", destination))
                            return true;
                        RejectPendingBoarding(bot, "A zone seam route that turns back on itself");
                        AbandonCamp(bot, "A zone seam route that turns back on itself");
                        return false;
                    }
                    _resolvedBoundaryStep = resolved;
                    _resolvedBoundaryZone = currentZone;
                }
                AutonomousZoneBoundaryRouting.Step step = _resolvedBoundaryStep.Value;
                if (Vector3.DistanceSquared(current, step.Inside) <= 96 * 96)
                    bot.WalkTo(step.Outside, bot.MaxSpeed);
                else
                {
                    _pathSegmentOrigin = current;
                    if (bot.movementComponent is NpcMovementComponent mover)
                    {
                        // Both seam points were validated by the itinerary. If
                        // this enters the goal zone, its final corridor was too.
                        Vector3? final = destinationZone == bot.CurrentRegion.GetZone((int)step.Outside.X, (int)step.Outside.Y)
                            ? destination : null;
                        mover.PathAcrossValidatedSeam(step.Inside, step.Outside, final, bot.MaxSpeed);
                    }
                    else bot.PathTo(step.Inside, bot.MaxSpeed);
                }
                return true;
            }

            // The canonical Detour destination is authoritative. Do not insert
            // per-bot lateral corridor waypoints: those cosmetic offsets made
            // otherwise valid routes cut toward wall and collision edges.
            bot.ForcePathReplot();
            _pathSegmentOrigin = current;
            if (validatedContinuation.HasValue && bot.movementComponent is NpcMovementComponent continuousMover)
                continuousMover.PathViaValidatedWaypoint(destination, validatedContinuation.Value, bot.MaxSpeed);
            else
                bot.PathTo(destination, bot.MaxSpeed);
            return true;
        }

        // How often a moving bot kept walking its old order although the new destination lies far from it (the walk
        // to the old one is finished first). Run 22: teleporter trips walked away this way; measured per caller.
        private const float RetargetDistance = 1_500f;
        // Kept orders still counted: new destination 400-1,500 from the old one (the far ones now retarget).
        private const float KeptOrderReportDistance = 400f;
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> KeptOrders = new();
        private static long _nextKeptOrderReportTick;

        private static void NoteKeptOrder(string caller, long now)
        {
            KeptOrders.AddOrUpdate(caller ?? "?", 1, (_, count) => count + 1);
            long next = System.Threading.Interlocked.Read(ref _nextKeptOrderReportTick);
            if (now < next || System.Threading.Interlocked.CompareExchange(ref _nextKeptOrderReportTick, now + 5 * 60_000, next) != next)
                return;
            var counts = KeptOrders.ToArray();
            KeptOrders.Clear();
            if (next == 0) return;
            Log.Info($"AUTONOMOUS_ROUTE_ORDER_KEPT total={counts.Sum(pair => pair.Value)} callers=\"" +
                     string.Join(", ", counts.OrderByDescending(pair => pair.Value).Take(10).Select(pair => $"{pair.Key}:{pair.Value}")) + "\"");
        }

        // A route stall (no 96 units of progress in 12 s) says nothing of why the bot stands. Run 24: 47 Hibernian bots
        // stood ~240 short of door 115000902 of their portal keep in Odin's Gate (292 give-ups) on a route that exists.
        private static long _nextRouteStallTraceTick;
        private static int _routeStallTraces;

        private void TraceRouteStall(GameBot bot, Vector3 current, Vector3 destination, long now)
        {
            // Owner 2026-11-04: a bot already at its destination is waiting, not stalled (19 of 27 traces in an hour); they
            // no longer use up the minute's budget of six lines either.
            if (!RouteStallTracePolicy.ShouldTrace(Vector2.Distance(new(current.X, current.Y), new(destination.X, destination.Y))))
                return;
            if (now >= System.Threading.Interlocked.Read(ref _nextRouteStallTraceTick))
            {
                System.Threading.Interlocked.Exchange(ref _nextRouteStallTraceTick, now + 60_000);
                System.Threading.Interlocked.Exchange(ref _routeStallTraces, 0);
            }
            if (System.Threading.Interlocked.Increment(ref _routeStallTraces) > 6) return;
            string mover = bot.movementComponent is NpcMovementComponent npcMover ? npcMover.DescribeRouteState() : "-";
            Log.Info($"AUTONOMOUS_ROUTE_STALL_TRACE bot={bot.Name} id={bot.DatabaseID} realm={GlobalConstants.RealmToName(bot.Realm)} " +
                     $"region={bot.CurrentRegionID} position={(int)current.X},{(int)current.Y},{(int)current.Z} " +
                     $"destination={(int)destination.X},{(int)destination.Y},{(int)destination.Z} " +
                     // Run 2026-10-28: five Albion party members stood 14 minutes at a Darkness Falls camp with a 0-node path to
                     // a point 5,000 units away; which camp, chain waypoint and group phase ordered it was not in the trace.
                     $"camp=\"{_camp?.Id}\" dfRoute=\"{_darknessFallsRouteKey}\" dfWaypoint={_darknessFallsNextWaypoint}/{_darknessFallsWaypoints?.Length ?? 0} " +
                     $"phase={_groupDirective?.Phase} {mover} " +
                     // Owner 2026-11-04: the zone step this bot is walking, if any (the Emain Macha 211>212 seam stall).
                     (_resolvedBoundaryStep is { } seamStep
                         ? $"resolvedStep={(int)seamStep.Inside.X},{(int)seamStep.Inside.Y}>{(int)seamStep.Outside.X},{(int)seamStep.Outside.Y} zone={_resolvedBoundaryZone?.ID}"
                         : "resolvedStep=none"));
        }

        // Run 29 (2026-10-20, Dun Dagda): the siege army's healers fought in the melee like everyone else, so they were
        // under attack or dead whenever their army fell, and not one Midgard attacker was raised (the 57 raises there were
        // Hibernian). Players kept their healers behind the line. A siege attacker that can raise, not hit for 5 seconds,
        // stays out of the melee: it steps back from an enemy closer than SiegeBackLineDistance and picks no fight while
        // its army is near, so its brain heals and raises (CheckHeals). Hit, it fights back as before.
        public const int SiegeBackLineDistance = 900;
        public const int SiegeBackLineArmyRadius = 2_500;

        private static bool IsSiegeBackLineHealer(GameBot bot) =>
            bot.ResurrectionSpell != null && GameLoop.GameLoopTime - bot.LastAttackedByEnemyTick >= AutonomousSiegeResurrection.QuietMilliseconds &&
            AutonomousSiegeResurrection.IsSiegeAttacker(bot);

        /// <summary>A back-line healer with an enemy close by steps away from it. True when it stepped.</summary>
        private bool HoldSiegeBackLine(GameBot bot, GameLiving enemy)
        {
            if (!IsSiegeBackLineHealer(bot) || !bot.IsWithinRadius(enemy, SiegeBackLineDistance))
                return false;
            Vector3 here = new(bot.X, bot.Y, bot.Z);
            Vector2 away = new(bot.X - enemy.X, bot.Y - enemy.Y);
            if (away.LengthSquared() < 1) away = new(1, 0);
            away = Vector2.Normalize(away) * 600;
            AutonomousThreatAwarePathing.SafeStep step = AutonomousThreatAwarePathing.ChooseStep(bot, here,
                new(bot.X + away.X, bot.Y + away.Y, bot.Z), 600);
            if (Vector3.DistanceSquared(step.Position, here) < 100 * 100)
                return false;
            if (bot.Brain is BotBrain brain) brain.ClearAggroList();
            bot.StopAttack();
            bot.PathTo(step.Position, bot.MaxSpeed);
            SetRvrStatus(bot, "Healing behind the line", "Siege back line", enemy.Name);
            return true;
        }

        /// <summary>A back-line healer picks no fight of its own while its army is near; the brain heals and raises.</summary>
        private static bool KeepsSiegeBackLine(GameBot bot, GameLiving enemy) =>
            IsSiegeBackLineHealer(bot) && bot.GetNPCsInRadius(SiegeBackLineArmyRadius).OfType<GameBot>()
                .Any(friend => friend != bot && friend.IsAlive && friend.Realm == bot.Realm && friend.IsAutonomousWorldBot);

        /// <summary>
        /// Diagnostics for AUTONOMOUS_ROUTE_RECOVERY: which of the controller's own plans the failed destination belongs to,
        /// and how far it sits above the walkable floor (TryFloor refuses a start more than 32 units above it).
        /// </summary>
        private string DescribeRecoveryDestination(GameBot bot, Vector3 destination)
        {
            string source = "other";
            if (_rvrTravelWaypoint.HasValue && Vector3.DistanceSquared(_rvrTravelWaypoint.Value, destination) < 4)
                source = "rvrTravelWaypoint";
            else if (_rvrApproachDestination.HasValue && Vector3.DistanceSquared(_rvrApproachDestination.Value, destination) < 4)
                source = "rvrApproach";
            else if (_keepTravelPoints != null && _keepTravelPoints.Any(point => Vector3.DistanceSquared(point, destination) < 4))
                source = "keepTravelPoint";
            else if (_camp != null && Math.Abs(_camp.X - destination.X) < 2 && Math.Abs(_camp.Y - destination.Y) < 2)
                source = "camp";
            // Owner 2026-11-07: 256 of 262 recoveries with a destination 200-500 units off the floor said "other". The RvR objective's own
            // point (a keep anchor, a patrol clearing, a march point) is named by its id so the next run says which kind it is.
            else if (_rvrDestination != null && Math.Abs(_rvrDestination.X - destination.X) < 2 && Math.Abs(_rvrDestination.Y - destination.Y) < 2)
                source = "rvrDestination:" + _rvrDestination.Id;
            string above = "noMesh";
            Zone zone = bot.CurrentRegion?.GetZone((int)destination.X, (int)destination.Y);
            if (zone != null && PathfindingProvider.Instance.IsAvailable && PathfindingProvider.Instance.HasNavmesh(zone))
            {
                Vector3? floor = PathfindingProvider.Instance.GetClosestPoint(zone, destination, 8, 8, 600,
                    PathfindingProvider.Instance.DefaultFilters);
                above = floor.HasValue ? ((int)(destination.Z - floor.Value.Z)).ToString() : "noFloor";
            }

            return $"destinationSource={source} destinationAboveFloor={above} destinationZone={zone?.ID ?? 0}";
        }

        private bool TryBeginLocalRouteRecovery(
            GameBot bot,
            Vector3 current,
            Vector3 destination,
            PathfindingStatus failureStatus,
            Vector3 failedDestination)
        {
            bot.GoalDiagnosticAttempt?.RouteFailed(failureStatus.ToString());

            // Owner 2026-11-02: a destination already underfoot is satisfied by standing there. Without this the
            // failed move counts as the first of three terminal route failures and the bot is relocated out of its
            // group; with it the order simply ends and the brain picks the next task from where it is.
            Zone orderZone = bot.CurrentRegion?.GetZone((int)destination.X, (int)destination.Y);
            if (AutonomousRouteRecoveryPolicy.IsInPlaceArrival(current, destination,
                    bot.CurrentZone != null && orderZone == bot.CurrentZone &&
                    PathfindingProvider.Instance.HasLineOfSight(bot.CurrentZone, current, destination,
                        PathfindingProvider.Instance.DefaultFilters)))
            {
                Log.Info($"AUTONOMOUS_ROUTE_ARRIVED_IN_PLACE bot={bot.Name} id={bot.DatabaseID} " +
                         $"realm={GlobalConstants.RealmToName(bot.Realm)} region={bot.CurrentRegionID} " +
                         $"position={(int)current.X},{(int)current.Y},{(int)current.Z} " +
                         $"destination={(int)destination.X},{(int)destination.Y},{(int)destination.Z} " +
                         $"distance={(int)Vector2.Distance(new(current.X, current.Y), new(destination.X, destination.Y))} " +
                         $"pathStatus={failureStatus} activity=\"{bot.PersistentRecord?.Activity}\"");
                bot.StopMovingOnPath();
                bot.StopMoving();
                ResetRouteOrderState();
                return true;
            }

            // Standing just off the walkable mesh, no route can start (several bots at once beside Vindsaul Faste and
            // Caer Diogel, 2026-10-13): step onto the nearest real floor, then plan again from there.
            if (AutonomousNavigationSurface.TryNearestWalkableFloor(PathfindingProvider.Instance, bot.CurrentZone, current, 300,
                    out Vector3 floorStep) &&
                bot.MoveInRegion(bot.CurrentRegionID, (int)floorStep.X, (int)floorStep.Y, (int)floorStep.Z, bot.Heading, true))
            {
                Log.Info($"AUTONOMOUS_FLOOR_STEP bot={bot.Name} id={bot.DatabaseID} region={bot.CurrentRegionID} " +
                         $"from={(int)current.X},{(int)current.Y},{(int)current.Z} to={(int)floorStep.X},{(int)floorStep.Y},{(int)floorStep.Z} " +
                         $"distance={Vector2.Distance(new(current.X, current.Y), new(floorStep.X, floorStep.Y)):0}");
                _routeStallReplans = 0;
                return true;
            }

            // The Jordheim exchange room has one collision pocket whose Detour
            // polygon is connected on paper but whose physical approach stops at
            // the same coordinates. Use the existing validated same-service
            // surface recovery immediately for that audited pocket instead of
            // making three bots at a time repeat identical side-step attempts.
            if (AutonomousRouteHotspotRepair.IsJordheimServicePocket(bot.CurrentRegionID, current) &&
                TryRecoverDisconnectedServiceApproach(bot))
                return true;

            if (_routeStallReplans == 0 || _routeRecoveryBaselineDistance < 0)
            {
                _routeRecoveryBaselineDistance = Vector2.Distance(
                    new(current.X, current.Y), new(destination.X, destination.Y));
            }
            _routeStallReplans++;
            // A PathTo order aimed at a short recovery corner can report a
            // partial path even while the actor still has a complete native
            // corridor to the real camp goal. Do not make the failed corner
            // the next recovery's onward goal or select it again.
            bool bypassFailedCorner = !AutonomousRouteRecoveryPolicy.ShouldAbandon(_routeStallReplans) &&
                AutonomousCorridorRecovery.ShouldBypassFailedCorner(
                    PathfindingProvider.Instance, bot.CurrentZone,
                    bot.CurrentRegion?.GetZone((int)destination.X, (int)destination.Y),
                    current, destination, _routeRecoveryWaypoint, failedDestination);
            Vector3 onwardDestination = bypassFailedCorner ? destination : failedDestination;
            Vector3? rejectedCorner = bypassFailedCorner ? failedDestination : null;
            if (AutonomousRouteRecoveryPolicy.ShouldAbandon(_routeStallReplans) ||
                !TryFindLocalRecoveryWaypoint(bot, current, destination, onwardDestination,
                    _routeStallReplans, rejectedCorner, out Vector3 recovery))
            {
                Log.Warn($"AUTONOMOUS_ROUTE_RECOVERY bot={bot.Name} id={bot.DatabaseID} " +
                         $"level={bot.Level} realm={GlobalConstants.RealmToName(bot.Realm)} class=\"{bot.ClassName}\" " +
                         $"goal=\"{bot.PersistentRecord?.CurrentGoal}\" target=\"{bot.PersistentRecord?.TargetName}\" " +
                         $"region={bot.CurrentRegionID} position={bot.X},{bot.Y},{bot.Z} " +
                         $"destination={(int)destination.X},{(int)destination.Y},{(int)destination.Z} " +
                         $"failedDestination={(int)failedDestination.X},{(int)failedDestination.Y},{(int)failedDestination.Z} " +
                         $"pathStatus={failureStatus} {DescribeRecoveryDestination(bot, destination)} " +
                         $"caller={_lastIssuePathCaller} issued={(_issuedRouteDestination.HasValue ? $"{(int)_issuedRouteDestination.Value.X},{(int)_issuedRouteDestination.Value.Y},{(int)_issuedRouteDestination.Value.Z}" : "none")} " +
                         $"botFloorZ={(int)bot.Z} replans={_routeStallReplans} " +
                         $"reason=\"three verified local recovery attempts failed; selecting a new goal\"");
                RejectPendingBoarding(bot, "The boarding approach exhausted collision-safe recovery");
                // Service and trainer interiors in the installed client meshes
                // sometimes live on a disconnected decorative component.  Once
                // three real path attempts prove that condition, place only this
                // autonomous actor on a validated point beside the same NPC.  It
                // can then complete the real interaction instead of retrying and
                // logging the identical partial path every twenty seconds.
                if (TryRecoverDisconnectedServiceApproach(bot))
                    return true;
                if (_trainingTrainer != null)
                {
                    RejectTrainerAnchor(bot, _trainingTrainer,
                        "The trainer approach exhausted collision-safe recovery");
                    return false;
                }

                // Capital egress already has a tightly-scoped authoritative
                // zone-point recovery. Apply it to a physical-stall failure as
                // well as an up-front corridor rejection.
                if (_camp != null && TryRecoverBlockedCapitalEgress(bot, _camp))
                    return true;
                if (_groupDirective != null &&
                    (AutonomousBotGroupCoordinator.IsAssemblyPhase(_groupDirective.Phase) ||
                     _groupDirective.Phase == "Regrouping") &&
                    AutonomousBotGroupCoordinator.ReportUnreachableRendezvous(bot, _groupDirective.GroupId,
                        "The assigned formation route exhausted collision-safe recovery"))
                {
                    ResetRouteOrderState();
                    return false;
                }
                if (TryEscapeTerminalRoutePocket(bot, current, "LocalRecoveryExhausted", destination))
                    return true;
                if (_camp != null && AutonomousCampRouteQuarantine.ReportFailure(_camp.Id, bot.DatabaseID))
                    Log.Warn($"AUTONOMOUS_CAMP_ROUTE_QUARANTINE camp=\"{_camp.Id}\" target=\"{_camp.MonsterName}\" " +
                             $"zone=\"{_camp.ZoneName}\" bots={AutonomousCampRouteQuarantine.DistinctBotsToQuarantine} " +
                             $"hours={AutonomousCampRouteQuarantine.QuarantineDuration.TotalHours:0}");
                AbandonCamp(bot, "The collision-safe route could not recover after three verified side steps");
                return false;
            }

            bot.StopMoving();
            bot.ForcePathReplot();
            _routeRecoveryWaypoint = recovery;
            _routeRecoveryArrivalRadius = Math.Clamp(Vector3.Distance(current, recovery) / 4, 4, 70);
            _nextMoveOrderTick = GameLoop.GameLoopTime + 1_500;
            _lastRoutePosition = current;
            _lastRouteProgressTick = GameLoop.GameLoopTime;
            _pathSegmentOrigin = current;
            bot.PathTo(recovery, bot.MaxSpeed);
            SetStatus(bot, "Recovering around blocked terrain", GoalText(),
                $"Taking verified navmesh side step {_routeStallReplans}/{RouteRecoveryAttemptsBeforeNewGoal} before resuming the same route",
                _camp?.MonsterName ?? string.Empty, _camp?.ZoneName ?? string.Empty);
            return true;
        }

        private float _routeRecoveryArrivalRadius = 70;
        private static bool TryFindLocalRecoveryWaypoint(
            GameBot bot,
            Vector3 current,
            Vector3 destination,
            Vector3 onwardDestination,
            int attempt,
            Vector3? rejectedCorner,
            out Vector3 recovery)
        {
            recovery = default;
            Zone zone = bot.CurrentZone;
            if (zone == null || !PathfindingProvider.Instance.IsAvailable)
                return false;

            // Recover along the existing corridor before trying geometric side
            // steps. A direction drawn straight at the final target can point
            // across a cliff/wall even when the real route is fully connected.
            if (!rejectedCorner.HasValue && AutonomousCorridorRecovery.TryNextCorner(PathfindingProvider.Instance, zone,
                    current, onwardDestination, out recovery))
                return true;

            Vector2 forward = new(destination.X - current.X, destination.Y - current.Y);
            if (forward.LengthSquared() < 1f)
                forward = new(0, 1);
            else
                forward = Vector2.Normalize(forward);

            int[][] angleOrders =
            [
                [90, -90, 135, -135, 180, 45, -45],
                [-90, 90, -135, 135, 180, -45, 45],
                [135, -135, 90, -90, 180, 45, -45],
            ];
            int[] angles = angleOrders[Math.Clamp(attempt - 1, 0, angleOrders.Length - 1)];
            float bestScore = float.MinValue;

            foreach (float radius in new[] { 220f, 340f, 460f })
            {
                foreach (int degrees in angles)
                {
                    float radians = degrees * MathF.PI / 180f;
                    Vector2 direction = new(
                        forward.X * MathF.Cos(radians) - forward.Y * MathF.Sin(radians),
                        forward.X * MathF.Sin(radians) + forward.Y * MathF.Cos(radians));
                    Vector3 raw = new(current.X + direction.X * radius, current.Y + direction.Y * radius, current.Z);
                    Vector3? surface = AutonomousNavigationSurface.MoveAlongGround(
                        PathfindingProvider.Instance, zone, current, raw);
                    if (!surface.HasValue || Vector3.DistanceSquared(current, surface.Value) < 80 * 80 ||
                        !AutonomousCorridorRecovery.IsOutsideFailedCorner(surface.Value, rejectedCorner) ||
                        !PathfindingProvider.Instance.HasLineOfSight(
                            zone, current, surface.Value, PathfindingProvider.Instance.DefaultFilters))
                        continue;

                    Zone onwardZone = bot.CurrentRegion?.GetZone((int)onwardDestination.X, (int)onwardDestination.Y);
                    if (onwardZone == zone && !AutonomousZoneItinerary.HasCompleteCorridor(
                            PathfindingProvider.Instance, zone, surface.Value, onwardDestination))
                        continue;

                    Vector2 achieved = new(surface.Value.X - current.X, surface.Value.Y - current.Y);
                    float lateral = MathF.Abs(forward.X * achieved.Y - forward.Y * achieved.X);
                    float clearance = achieved.Length();
                    float score = lateral * 2f + clearance;
                    if (score <= bestScore)
                        continue;
                    bestScore = score;
                    recovery = surface.Value;
                }
            }
            return bestScore > float.MinValue;
        }

        /// <summary>
        /// Owner 2026-11-23: the bot holds a PathFound route but cannot walk its first leg (a keep wall or a ledge
        /// between it and the next node). The nudge is the small along-the-path attempt used only in the terminal gap
        /// where the existing escape would otherwise return false; it never replaces a recovery that works.
        /// </summary>
        private bool TryNudgeAlongPath(GameBot bot, Vector3 current, Vector3 destination, bool startIfNeeded)
        {
            if (bot == null)
                return false;
            if (!startIfNeeded && !_nudgeActive)
                return false;
            if (!bot.IsAlive)
            {
                ResetNudgeSequence();
                return false;
            }

            long now = GameLoop.GameLoopTime;
            if (_nudgeActive && AutonomousRouteNudgePolicy.ShouldStop(
                    DestinationChanged(destination), LeftNudgePocket(bot, current), NudgeProgressed(current, destination)))
                ResetNudgeSequence();

            if (!_nudgeActive)
            {
                if (!startIfNeeded || !NudgeAllowed(bot))
                    return false;
                _nudgeActive = true;
                _nudgeStartedTick = now;
                _nudgeAnchor = current;
                _nudgeAnchorRegion = bot.CurrentRegionID;
                _nudgeDestination = destination;
                _nudgeAttempt = 0;
                _nudgeNextTick = now;
                _nudgeBaselineDistance = Vector2.Distance(new(current.X, current.Y), new(destination.X, destination.Y));
            }
            else if (!NudgeAllowed(bot))
            {
                // Combat/aggro/casting and every other protected state: wait, never move the bot now. The sequence
                // stays for the next tick (or is reset by a destination change), exactly like the existing escape hold.
                return false;
            }

            if (now < _nudgeNextTick)
                return true;

            int next = _nudgeAttempt + 1;
            float distance = AutonomousRouteNudgePolicy.DistanceForAttempt(next);
            if (distance <= 0f)
            {
                MarkNudgeExhausted(destination, now);
                ResetNudgeSequence();
                return false;
            }

            if (!TryGetNudgeNode(bot, current, distance, out Vector3 node))
            {
                MarkNudgeExhausted(destination, now);
                ResetNudgeSequence();
                return false;
            }

            int fromX = (int)bot.X, fromY = (int)bot.Y, fromZ = (int)bot.Z;
            if (!bot.MoveTo(bot.CurrentRegionID, (int)Math.Round(node.X), (int)Math.Round(node.Y),
                    (int)Math.Round(node.Z), bot.Heading))
            {
                MarkNudgeExhausted(destination, now);
                ResetNudgeSequence();
                return false;
            }

            _nudgeAttempt = next;
            _nudgeNextTick = now + AutonomousRouteNudgePolicy.IntervalMilliseconds;
            _nudgeBaselineDistance = Vector2.Distance(new(bot.X, bot.Y), new(destination.X, destination.Y));
            _lastRoutePosition = new(bot.X, bot.Y, bot.Z);
            _lastRouteProgressTick = now;
            _routeStallReplans = 0;
            _routeRecoveryWaypoint = null;
            _nextMoveOrderTick = 0;
            bot.ForcePathReplot();
            Log.Info($"AUTONOMOUS_ROUTE_NODE_NUDGE bot={bot.Name} id={bot.DatabaseID} " +
                     $"realm={GlobalConstants.RealmToName(bot.Realm)} region={bot.CurrentRegionID} " +
                     $"attempt={_nudgeAttempt}/{AutonomousRouteNudgePolicy.MaxAttempts} distance={distance:0} " +
                     $"elapsedSeconds={(now - _nudgeStartedTick) / 1000} " +
                     $"from={fromX},{fromY},{fromZ} to={(int)node.X},{(int)node.Y},{(int)node.Z} " +
                     $"destination={(int)destination.X},{(int)destination.Y},{(int)destination.Z} " +
                     $"caller={_lastIssuePathCaller} pocketFailures={_terminalRouteFailuresInPocket} " +
                     $"activity=\"{bot.PersistentRecord?.Activity}\"");
            return true;
        }

        private bool TryEscalateNudge(GameBot bot, Vector3 current, Vector3 destination)
        {
            if (!_nudgeActive)
                return false;
            long now = GameLoop.GameLoopTime;
            if (AutonomousRouteNudgePolicy.ShouldStop(
                    DestinationChanged(destination), LeftNudgePocket(bot, current), NudgeProgressed(current, destination)))
            {
                ResetNudgeSequence();
                return false;
            }
            if (now < _nudgeNextTick)
                return false;
            // A bot that is moving again and made progress since the last nudge must not be moved a second time.
            if (!AutonomousRouteRecoveryPolicy.ShouldRecoverActiveRouteStall(
                    _lastRouteProgressTick, now, RouteStallReplotMilliseconds))
                return false;
            return TryNudgeAlongPath(bot, current, destination, startIfNeeded: false);
        }

        private bool NudgeAllowed(GameBot bot)
        {
            if (bot == null || !bot.IsAutonomousWorldBot || bot.IsTemporaryGroupHelper || bot.IsPlayerLedGroup)
                return false;
            if (bot.IsOnStableMasterRoute || _pendingStableChoice != null)
                return false;
            if (bot.CurrentZone?.IsDungeon == true)
                return false;
            if (AutonomousStuckWatchdog.IsHoldingActivity(bot.PersistentRecord?.Activity))
                return false;
            if (AutonomousRealmRaid.Protects(bot) ||
                AutonomousRvrEventLayer.ProtectsParticipantFromInactivity(bot, GameLoop.GameLoopTime))
                return false;
            if (BattlegroundBrackets.IsBattlegroundRegion(bot.CurrentRegionID))
                return false;
            if (_groupDirective != null &&
                (AutonomousBotGroupCoordinator.IsAssemblyPhase(_groupDirective.Phase) ||
                 _groupDirective.Phase == "Regrouping"))
                return false;
            if (_lastIssuePathCaller == nameof(FollowDynamicGroupLeader))
                return false;
            BotBrain brain = bot.Brain as BotBrain;
            return AutonomousRouteRecoveryPolicy.MayRelocate(bot.IsAlive, bot.InCombat, bot.IsAttacking,
                bot.IsCasting, brain?.HasAggro == true);
        }

        private bool TryGetNudgeNode(GameBot bot, Vector3 current, float distance, out Vector3 node)
        {
            node = default;
            if (bot.movementComponent is not NpcMovementComponent mover)
                return false;
            if (!mover.TryGetPathNodeAtDistance(distance, true, out node))
                return false;
            if (Vector3.Distance(current, node) < AutonomousRouteNudgePolicy.MinimumNudgeDistance)
                return false;
            Zone zone = bot.CurrentRegion?.GetZone((int)node.X, (int)node.Y);
            if (zone == null || zone.IsDungeon)
                return false;
            return !IsInsideEnemyKeep(bot, node);
        }

        private static bool IsInsideEnemyKeep(GameBot bot, Vector3 point)
        {
            foreach (AbstractGameKeep keep in GameServer.KeepManager.GetKeepsOfRegion(bot.CurrentRegionID))
            {
                if (keep.Realm == eRealm.None || keep.Realm == bot.Realm)
                    continue;
                float radius = keep.Area?.Radius ?? 3000;
                if (Vector2.Distance(new(point.X, point.Y), new(keep.X, keep.Y)) <= radius)
                    return true;
            }
            return false;
        }

        private bool DestinationChanged(Vector3 destination) =>
            Vector3.DistanceSquared(_nudgeDestination, destination) > 96f * 96f;

        private bool LeftNudgePocket(GameBot bot, Vector3 current) =>
            AutonomousRouteRecoveryPolicy.HasLeftFailurePocket(_nudgeAnchorRegion, bot.CurrentRegionID,
                _nudgeAnchor, current);

        private bool NudgeProgressed(Vector3 current, Vector3 destination) =>
            _nudgeBaselineDistance >= 0f &&
            Vector2.Distance(new(current.X, current.Y), new(destination.X, destination.Y)) <=
            _nudgeBaselineDistance - AutonomousRouteNudgePolicy.ProgressDistance;

        /// <summary>The five attempts are a bounded recovery, never a teleport loop: after them the existing
        /// relocation/abandon path owns this destination for ten minutes or until the destination changes.</summary>
        private void MarkNudgeExhausted(Vector3 destination, long now)
        {
            _nudgeExhaustedDestination = destination;
            _nudgeExhaustedUntil = now + 10 * 60_000;
        }

        private bool NudgeExhausted(Vector3 destination) =>
            _nudgeExhaustedUntil > GameLoop.GameLoopTime &&
            Vector3.DistanceSquared(_nudgeExhaustedDestination, destination) <= 96f * 96f;

        private void ResetNudgeSequence()
        {
            _nudgeActive = false;
            _nudgeAttempt = 0;
            _nudgeNextTick = 0;
            _nudgeStartedTick = 0;
            _nudgeAnchor = default;
            _nudgeAnchorRegion = 0;
            _nudgeDestination = default;
            _nudgeBaselineDistance = -1f;
        }

        // Owner 2026-11-14: site and destination say which of the five callers failed and where it was going. The issued
        // destination alone is the last order, not always the one that failed (35 of 53 lines at a teleporter showed the bot's own spot).
        private bool TryEscapeTerminalRoutePocket(GameBot bot, Vector3 current, string site, Vector3 destination)
        {
            // Owner 2026-11-02: never take a bot out of a fight. The pocket step and the floor correction already
            // refused to move a bot in combat; this ladder ended in a teleport and did not. A held bot keeps
            // fighting, no failure is counted while the fight lasts, and the route is retried when it ends.
            BotBrain holdBrain = bot.Brain as BotBrain;
            if (!AutonomousRouteRecoveryPolicy.MayRelocate(bot.IsAlive, bot.InCombat, bot.IsAttacking,
                    bot.IsCasting, holdBrain?.HasAggro == true))
            {
                Log.Info($"AUTONOMOUS_ROUTE_RELOCATION_HELD bot={bot.Name} id={bot.DatabaseID} " +
                         $"realm={GlobalConstants.RealmToName(bot.Realm)} region={bot.CurrentRegionID} " +
                         $"position={(int)current.X},{(int)current.Y},{(int)current.Z} alive={bot.IsAlive} " +
                         $"combat={bot.InCombat} attacking={bot.IsAttacking} casting={bot.IsCasting} " +
                         $"aggro={holdBrain?.HasAggro == true} kind={bot.PersistentRecord?.ObjectiveKind} " +
                         $"activity=\"{bot.PersistentRecord?.Activity}\"");
                return true;
            }

            long now = GameLoop.GameLoopTime;
            bool repeated = AutonomousRouteRecoveryPolicy.IsSameRepeatedFailurePocket(
                _lastTerminalRouteFailureRegion, bot.CurrentRegionID,
                _lastTerminalRouteFailurePosition, current, now - _lastTerminalRouteFailureTick);
            _terminalRouteFailuresInPocket = repeated ? _terminalRouteFailuresInPocket + 1 : 1;
            // A column slot that cannot be reached is remembered, so the rest of the army walks to the keep (AutonomousMarchSlotMemory).
            if (_lastIssuePathCaller == "TryMarchWithArmy" && _issuedRouteDestination.HasValue && _marchSlotOrdered.HasValue &&
                Vector3.DistanceSquared(_issuedRouteDestination.Value, _marchSlotOrdered.Value) < 96 * 96)
                AutonomousMarchSlotMemory.MarkUnreachable(bot.CurrentRegionID, _marchSlotOrdered.Value.X, _marchSlotOrdered.Value.Y, GameLoop.GameLoopTime);
            // 2026-11-08: 96 escapes from x=720832 (region 100) came with no ROUTE_RECOVERY line, so nothing said which route failed.
            // Owner 2026-11-09: the line is for bots that really cannot reach their destination. Of 3,330 lines in ten hours, 68%
            // were bots that were moving (a long walk counted leg by leg) and 15% were bots waiting at a teleporter with no route
            // order at all; neither is written any more. The failure is still counted and the escape ladder below is unchanged.
            var pathStatus = (bot.movementComponent as NpcMovementComponent)?.LastPathfindingStatus;
            bool waitingWithoutRoute = !_issuedRouteDestination.HasValue &&
                (pathStatus == PathfindingStatus.PathFound || pathStatus == PathfindingStatus.NotSet);
            if (!bot.IsMoving && !waitingWithoutRoute)
                Log.Info($"AUTONOMOUS_ROUTE_TERMINAL_FAILURE bot={bot.Name} id={bot.DatabaseID} region={bot.CurrentRegionID} " +
                         $"position={(int)current.X},{(int)current.Y},{(int)current.Z} count={_terminalRouteFailuresInPocket} repeated={repeated} " +
                         $"caller={_lastIssuePathCaller} issued={(_issuedRouteDestination.HasValue ? $"{(int)_issuedRouteDestination.Value.X},{(int)_issuedRouteDestination.Value.Y},{(int)_issuedRouteDestination.Value.Z}" : "none")} " +
                         $"pathStatus={pathStatus} moving={bot.IsMoving} site={site} " +
                         $"destination={(int)destination.X},{(int)destination.Y},{(int)destination.Z} " +
                         $"zone={bot.CurrentZone?.ID}->{bot.CurrentRegion?.GetZone((int)destination.X, (int)destination.Y)?.ID} " +
                         $"activity=\"{bot.PersistentRecord?.Activity}\"");
            _lastTerminalRouteFailureRegion = bot.CurrentRegionID;
            // Anchor the pocket at its first failure; moving it with every
            // failure let a bot alternating between two spots reset the count.
            if (!repeated)
                _lastTerminalRouteFailurePosition = current;
            _lastTerminalRouteFailureTick = now;

            // Owner 2026-11-14: a member whose route to its leader failed is moved beside the leader (MoveTo), not thrown to a keep
            // far from its group. Any dynamic group; the leader's fight does not hold it.
            if (_lastIssuePathCaller == nameof(FollowDynamicGroupLeader) && _groupDirective?.Leader is { IsAlive: true } joinLeader &&
                joinLeader != bot && joinLeader.CurrentRegionID == bot.CurrentRegionID &&
                AutonomousRouteRecoveryPolicy.MayJoinLeader(joinLeader.IsOnStableMasterRoute,
                    joinLeader.CurrentZone is Zone leaderZone &&
                    AutonomousZonePockets.Contains(leaderZone.ID, joinLeader.X, joinLeader.Y, joinLeader.Z)))
            {
                if (AutonomousGroupMemberStall.MoveBesideLeader(bot, joinLeader))
                {
                    Log.Info($"AUTONOMOUS_GROUP_MEMBER_JOINED_LEADER bot={bot.Name} id={bot.DatabaseID} leader={joinLeader.Name} " +
                             $"region={bot.CurrentRegionID} from={(int)current.X},{(int)current.Y},{(int)current.Z} " +
                             $"to={bot.X},{bot.Y},{bot.Z} leaderAt={joinLeader.X},{joinLeader.Y},{joinLeader.Z} failures={_terminalRouteFailuresInPocket}");
                    ResetRouteOrderState();
                    ResetRepeatedRouteFailures();
                    bot.MarkAutonomousStateDirty();
                    AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Recovery);
                    return true;
                }
            }

            Vector3 escape;
            ushort escapeRegion;
            string escapeName;
            // 2026-10-16 (owner's session, Camelot Hills): Haroorwin failed the same route every 7 seconds for minutes,
            // each failure an 800-query, 2-9 second AI turn that froze the server (rubberbanding). Every escape was a short
            // hop beside the pocket and reset the failure count, so it never reached the real relocation. Repeated
            // failures in one spot now skip the short hops.
            bool localHopsLeft = _terminalRouteFailuresInPocket < AutonomousRouteRecoveryPolicy.FailuresBeforeSafeRelocation;
            if (localHopsLeft && _camp != null &&
                AutonomousRouteHotspotRepair.TryGetAuditedCampEscape(
                    PathfindingProvider.Instance, bot.CurrentRegion, bot.CurrentRegionID,
                    _camp.MonsterName, current, out escape))
            {
                escapeRegion = bot.CurrentRegionID;
                escapeName = _camp.ZoneName;
            }
            else if (localHopsLeft && AutonomousRouteHotspotRepair.TryGetImmediateEscape(
                    PathfindingProvider.Instance, bot.CurrentRegion, bot.CurrentRegionID, current, out escape))
            {
                escapeRegion = bot.CurrentRegionID;
                escapeName = bot.CurrentZone?.Description ?? $"region {escapeRegion}";
            }
            else if (localHopsLeft && _camp != null &&
                     AutonomousRouteHotspotRepair.TryResolveStarterDungeonRouteSurface(
                         PathfindingProvider.Instance, bot.CurrentRegion, bot.CurrentRegionID,
                         _camp.RegionId, current, out escape))
            {
                escapeRegion = bot.CurrentRegionID;
                escapeName = bot.CurrentZone?.Description ?? $"region {escapeRegion}";
            }
            else if (_terminalRouteFailuresInPocket >= AutonomousRouteRecoveryPolicy.FailuresBeforeSafeRelocation &&
                     AutonomousRealmRaid.TryDungeonRegroupPoint(bot, out ushort raidRegion, out Vector3 raidFront) &&
                     Vector3.DistanceSquared(current, raidFront) > 300f * 300f)
            {
                // A raider inside its raid's dungeon rejoins the raid front, not its capital. Run 9 (2026-10-14):
                // Hibernia's Darkness Falls raiders arriving at the entrance (46,325 / 40,969) could not route the
                // 15,000+ units to the front, were sent to Tir na Nog, rode back and failed again, 338 times.
                escapeRegion = raidRegion;
                escape = raidFront;
                escapeName = "the raid front";
            }
            else
            {
                // A walled-off pocket (navmesh/pockets.json) has no way out: relocate at the first
                // failure instead of after several.
                bool knownPocket = bot.CurrentZone is Zone pocketZone &&
                    AutonomousZonePockets.Contains(pocketZone.ID, current.X, current.Y, current.Z);
                bool terminalGap = _terminalRouteFailuresInPocket < AutonomousRouteRecoveryPolicy.FailuresBeforeSafeRelocation &&
                    !knownPocket;
                // Owner 2026-11-23: the small along-the-path attempt comes after every short hop and before the
                // relocation. It is a smaller recovery than a relocation; if it does not apply or fails, the
                // existing gap/relocation behavior below runs exactly as before. A walled-off known pocket keeps
                // its existing immediate relocation.
                if (!knownPocket && !NudgeExhausted(destination) &&
                    TryNudgeAlongPath(bot, current, destination, startIfNeeded: true))
                    return true;
                ResetNudgeSequence();
                if (terminalGap)
                    return false;
                // Owner 2026-12-06: the relocation of an RvR bot is a death and a release in full (GameBot.RecoverStrandedAsRelease):
                // a leader hands the role on first, and the bot waits at its release point as a casualty. Ferginorron, leader of
                // hibernia-06f74b-370, was thrown to Druim Ligen as a plain move: the regroup point stayed on a cut-off patch of
                // Breifine, and from the keep he cycled on the 207/211 border and was thrown back, for 45 minutes. Waiting at
                // the keep as a released leader, the regroup moves there (RVR_REGROUP_AT_BORDER_KEEP).
                ushort strandedSourceRegion = bot.CurrentRegionID;
                ushort strandedSourceZone = bot.CurrentZone?.ID ?? 0;
                if (AutonomousObjectiveAssignments.Is(bot, eAutonomousObjectiveKind.RvR) &&
                    bot.RecoverStrandedAsRelease(out bool strandedLeader, out GameBot strandedSuccessor))
                {
                    // As the plain escape below does: the seams this bot quarantined from that zone belong to the pocket it left.
                    ClearZonePointQuarantine(bot, strandedSourceRegion, strandedSourceZone, _camp?.RegionId ?? 0);
                    Log.Info($"AUTONOMOUS_ROUTE_POCKET_ESCAPE bot={bot.Name} id={bot.DatabaseID} " +
                             $"from={_lastTerminalRouteFailureRegion}:{(int)current.X},{(int)current.Y},{(int)current.Z} " +
                             $"to={bot.CurrentRegionID}:{bot.X},{bot.Y},{bot.Z} as=release " +
                             $"terminalFailures={_terminalRouteFailuresInPocket} kind={bot.PersistentRecord?.ObjectiveKind} site={site} " +
                             $"destination={(int)destination.X},{(int)destination.Y},{(int)destination.Z} " +
                             $"wasLeader={strandedLeader} successor=\"{strandedSuccessor?.Name ?? "none"}\"");
                    ResetNudgeSequence();
                    ResetRouteOrderState();
                    ResetRepeatedRouteFailures();
                    bot.MarkAutonomousStateDirty();
                    AutonomousBotStatusPersistence.Queue(bot);
                    AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Recovery);
                    return true;
                }
                // Owner 2026-11-02: an RvR bot is never relocated to its capital. The capital is where its group
                // is not, so a failed hundred units at the muster cost it the whole siege: it walked back instead
                // of standing with the army. It goes to its army's muster in this frontier, else to the border keep
                // of its own realm in this region - both places its group can reach.
                if (AutonomousObjectiveAssignments.Is(bot, eAutonomousObjectiveKind.RvR) &&
                    AutonomousRvrRecovery.TryPick(true, current, AutonomousRvrRecovery.Candidates(bot, current),
                        out AutonomousRvrRecovery.RecoveryPoint rally))
                {
                    escapeRegion = rally.RegionId;
                    escape = rally.Position;
                    escapeName = rally.Name;
                }
                else
                {
                    AutonomousStuckWatchdog.CapitalLocation capital = AutonomousStuckWatchdog.SafeCapitalFor(bot.Realm);
                    if (capital.RegionId == 0)
                        return false;
                    escapeRegion = capital.RegionId;
                    escape = new(capital.X, capital.Y, capital.Z);
                    escapeName = capital.Name;
                }
            }

            ushort failedSourceRegion = bot.CurrentRegionID;
            ushort failedSourceZone = bot.CurrentZone?.ID ?? 0;
            ushort failedTargetRegion = _camp?.RegionId ?? 0;
            bool moved = escapeRegion == bot.CurrentRegionID
                ? bot.MoveInRegion(escapeRegion, (int)Math.Round(escape.X), (int)Math.Round(escape.Y),
                    (int)Math.Round(escape.Z), bot.Heading, true)
                : bot.MoveTo(escapeRegion, (int)Math.Round(escape.X), (int)Math.Round(escape.Y),
                    (int)Math.Round(escape.Z), bot.Heading);
            if (!moved)
                return false;

            ClearZonePointQuarantine(bot, failedSourceRegion, failedSourceZone, failedTargetRegion);

            Log.Info($"AUTONOMOUS_ROUTE_POCKET_ESCAPE bot={bot.Name} id={bot.DatabaseID} " +
                     $"from={_lastTerminalRouteFailureRegion}:{(int)current.X},{(int)current.Y},{(int)current.Z} " +
                     $"to={escapeRegion}:{(int)escape.X},{(int)escape.Y},{(int)escape.Z} " +
                     $"terminalFailures={_terminalRouteFailuresInPocket} combat={bot.InCombat} " +
                     $"attacking={bot.IsAttacking} kind={bot.PersistentRecord?.ObjectiveKind} site={site} " +
                     $"destination={(int)destination.X},{(int)destination.Y},{(int)destination.Z} " +
                     $"activity=\"{bot.PersistentRecord?.Activity}\"");
            ResetRouteOrderState();
            // A short hop keeps the pocket's failure count (the bot comes back to the same spot); a real relocation clears it.
            if (!localHopsLeft || escapeRegion != failedSourceRegion ||
                Vector3.DistanceSquared(_lastTerminalRouteFailurePosition, escape) > AutonomousRouteRecoveryPolicy.RepeatedFailureRadius * AutonomousRouteRecoveryPolicy.RepeatedFailureRadius * 16)
                ResetRepeatedRouteFailures();
            bot.MarkAutonomousStateDirty();
            AutonomousBotStatusPersistence.Queue(bot);
            AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Recovery);
            SetStatus(bot, "Escaped disconnected terrain", GoalText(),
                $"Reached validated ground in {escapeName}; resuming the same goal",
                _camp?.MonsterName ?? string.Empty, _camp?.ZoneName ?? escapeName, true);
            return true;
        }

        private static void ClearZonePointQuarantine(GameBot bot, ushort sourceRegion,
            ushort sourceZone, ushort targetRegion)
        {
            if (bot == null || sourceRegion == 0 || targetRegion == 0)
                return;
            long botId = bot.DatabaseID > 0 ? bot.DatabaseID : bot.ObjectID;
            string prefix = $"{botId}:{sourceRegion}:{sourceZone}:{targetRegion}:";
            // Enumerate the dictionary itself: .Keys takes every bucket lock of
            // this server-wide table on each call; the enumerator is lock-free.
            foreach (KeyValuePair<string, long> entry in FailedZonePointUntil)
                if (entry.Key.StartsWith(prefix, StringComparison.Ordinal))
                    FailedZonePointUntil.TryRemove(entry.Key, out _);
        }

        private void ResetRepeatedRouteFailures()
        {
            _lastTerminalRouteFailureRegion = 0;
            _lastTerminalRouteFailurePosition = default;
            _lastTerminalRouteFailureTick = 0;
            _terminalRouteFailuresInPocket = 0;
        }

        private void RejectPendingBoarding(GameBot bot, string reason)
        {
            if (_pendingStableChoice is not { } stable)
                return;
            if (_groupDirective?.ObjectiveKind == eAutonomousObjectiveKind.GroupPve &&
                AutonomousBotGroupCoordinator.IsAssemblyPhase(_groupDirective.Phase))
                _meetupHorseFailedGroupId = _groupDirective.GroupId;
            _failedBoardingMasters[stable.Master] = GameLoop.GameLoopTime + 10 * 60_000;
            if (reason.Contains("exhausted", StringComparison.OrdinalIgnoreCase) ||
                reason.Contains("connected zone seam", StringComparison.OrdinalIgnoreCase))
            {
                _stableSourceQuarantine.Mark(bot.CurrentRegionID, bot.CurrentZone?.ID ?? 0,
                    new(bot.X, bot.Y, bot.Z));
            }
            _pendingStableChoice = null;
            _nextStableCheckTick = 0;
            Log.Warn($"AUTONOMOUS_STABLE_APPROACH_FAILED bot=\"{bot.Name}\" id={bot.DatabaseID} level={bot.Level} " +
                     $"realm={GlobalConstants.RealmToName(bot.Realm)} group=\"{_groupDirective?.GroupId}\" master=\"{stable.Master.Name}\" " +
                     $"ticket=\"{stable.Ticket.Id_nb}\" region={bot.CurrentRegionID} position={bot.X},{bot.Y},{bot.Z} " +
                     $"reason=\"{reason}\" retryAfterSeconds=600");
        }

        /// <summary>
        /// Owner 2026-12-03: entering an autonomous group makes the group's task authoritative. Forget the solo task
        /// and plan (RvR destination, ambush pause, camp, route, recovery and porter state) before the group pulse
        /// chooses the new one. States that belong to the group or to the character are kept: dead/released, waiting at
        /// the frontier keep, relic duty, duel, combat, resources and inventory. A hidden stealth class is also taken out
        /// of stealth; the group may hide again only if every member can.
        /// </summary>
        public static bool ShouldResetSoloStateForGroupJoin(bool autonomousWorldBot, bool temporaryGroupHelper,
            bool playerLedGroup) =>
            autonomousWorldBot && !temporaryGroupHelper && !playerLedGroup;

        private void ResetSoloStateForGroupJoin(GameBot bot)
        {
            if (bot == null || !ShouldResetSoloStateForGroupJoin(bot.IsAutonomousWorldBot, bot.IsTemporaryGroupHelper,
                    bot.IsPlayerLedGroup))
                return;

            bool fighting = bot.InCombat || bot.IsAttacking || bot.Brain is BotBrain { HasAggro: true };

            _camp = null;
            _restingCamp = null;
            _rvrDestination = null;
            _rvrApproachDestination = null;
            _patrolDestination = null;
            _pendingStableChoice = null;
            _keepPlanning = null;
            _keepTravelPoints = null;
            _keepTravelKey = null;
            _keepTravelLastPosition = null;
            _soloRvrBorderStaged = false;
            _soloRvrStagingPoint = null;
            _soloRvrStagingInOwnArea = false;
            _soloRvrBorderKeep = null;
            _soloRvrFacedAt = null;
            _campStartedTick = 0;
            _emptyCampSinceTick = 0;
            _nextPlanTick = 0;
            _nextRvrPlanReview = 0;
            _rvrSharedEvent = false;
            _rvrIntent = AutonomousRvrEventLayer.Intent.Roam;
            _ambushPauseUntil = 0;
            _ambushFacingPause = 0;
            _ambushFacingHeading = null;
            _recoverAfterSoloDeath = false;
            _soloDeathRecoveryUntilTick = 0;
            _recoverBeforeNextCampTarget = false;
            _regroupRouteCleared = false;
            _dungeonRouteResting = false;
            _battlegroundPortalResting = false;
            _soloRvrResting = false;
            _frontierPorter = null;
            _nextPorterSearch = 0;
            bot.TempProperties.RemoveProperty(AutonomousFrontierTransport.RequestKey);
            bot.TempProperties.RemoveProperty("RvrSupplying");
            ResetTownIdle();
            ClearTownPort();
            ResetRouteOrderState();
            if (bot.PersistentRecord != null)
                bot.PersistentRecord.CurrentCampId = string.Empty;

            bot.WakeRecoveryRest();
            if (bot.IsStealthed)
                bot.Stealth(false);

            if (!fighting && !bot.IsOnStableMasterRoute)
            {
                bot.StopFollowing();
                bot.TargetObject = null;
                bot.StopMovingOnPath();
                bot.StopMoving();
            }
        }

        private void ResetRouteOrderState()
        {
            _capitalTransit = null;
            _resolvedBoundaryStep = null;
            _resolvedBoundaryZone = null;
            _nextMoveOrderTick = 0;
            _issuedRouteDestination = null;
            _routeRecoveryWaypoint = null;
            _routeRecoveryBaselineDistance = -1f;
            _routeInterruptedByCombat = false;
            _lastRouteProgressTick = 0;
            _routeStallReplans = 0;
            _verifiedApproachTarget = null;
            _verifiedApproachPoint = null;
            _verifiedApproachZone = null;
            _verifiedApproachRadius = 0;
            ResetNudgeSequence();
        }

        private void SetStatus(
            GameBot bot,
            string activity,
            string goal,
            string progress,
            string target = "",
            string destination = "",
            bool forceSave = false)
        {
            OfflineWorldBotRecord record = bot.PersistentRecord;
            if (record == null)
                return;

            bool durableChanged = record.Activity != activity || record.CurrentGoal != goal ||
                                  record.TargetName != target || record.TravelDestination != destination;
            bool progressChanged = record.ObjectiveProgress != progress;
            bool changed = durableChanged || progressChanged;
            if (!changed && !forceSave)
                return;

            record.Activity = activity ?? string.Empty;
            // Owner 2026-11-02: the column is NOT NULL, and this line used to copy a null goal straight through, so one
            // bot failed every save with "NOT NULL constraint failed: offline_world_bots.CurrentGoal" (Ingaenrun, 147
            // attempts in a row) and its state stopped being persisted at all. Coerced like its neighbours.
            record.CurrentGoal = goal ?? string.Empty;
            record.ObjectiveProgress = progress;
            record.TargetName = target ?? string.Empty;
            record.TravelDestination = destination ?? string.Empty;
            // Activity changes are immediately visible in memory and queued,
            // while rapidly changing progress text is coalesced. Never block an
            // NPC think thread on a SQLite transaction.
            if (durableChanged || forceSave || GameServiceUtils.ShouldTick(_nextStatusSaveTick))
            {
                _nextStatusSaveTick = GameLoop.GameLoopTime + 12_000 + bot.ObjectID % 4_000;
                bot.MarkAutonomousStateDirty();
                AutonomousBotStatusPersistence.Queue(bot);
            }
        }

        // Owner 2026-11-03: a party on RvR duty has no XP camp, so outside the assembly phase this fell through to
        // "Find a reachable level-appropriate XP camp" - six members fighting keep guards showed a hunting goal while
        // their healers showed the RvR one. An RvR party keeps its shared goal in every phase.
        private string GoalText() => _groupDirective?.IsDynamic == true &&
            (AutonomousBotGroupCoordinator.IsAssemblyPhase(_groupDirective.Phase) ||
             _groupDirective.ObjectiveKind == eAutonomousObjectiveKind.RvR)
            ? _groupDirective.SharedGoal
            : _camp == null
            ? "Find a reachable level-appropriate XP camp"
            : $"Grind {_camp.MonsterName} in {_camp.ZoneName}";

        // Level 0 creatures are real XP targets (5 XP each; blue to a level 1
        // character), so they are no longer excluded. Pets, guards, service
        // NPCs and untargetable/peaceful objects remain excluded below.
        private static bool IsExperienceMonster(GameNPC npc) =>
            npc?.ObjectState is GameObject.eObjectState.Active && npc.Realm == eRealm.None && npc.Brain != null &&
            (npc.Flags & (GameNPC.eFlags.PEACE | GameNPC.eFlags.CANTTARGET)) == 0 &&
            npc is not GameMerchant && npc is not GameGuard && npc is not GameTaxi &&
            npc is not GameSummonedPet && npc is not GameKeepGuard && npc is not GameTrainer &&
            npc is not GameTeleporter && npc is not GameHealer && npc is not CraftNPC &&
            !AutonomousNeutralTownPolicy.IsTownResident(npc);

        private static bool IsZoneAccessible(eRealm realm, Zone zone)
        {
            if (zone?.ZoneRegion == null ||
                !AutonomousCapnBryGoalCatalog.IsClassicOrShroudedIslesExpansion(zone.ZoneRegion.Expansion))
                return false;
            if (zone.IsDungeon && (!AutonomousDungeonPolicy.IsSupportedDungeonZone(zone.ID) ||
                                   !PathfindingProvider.Instance.HasNavmesh(zone)))
                return false;
            if (zone.ZoneRegion.ID == AutonomousDarknessFallsPolicy.RegionId)
                return AutonomousDungeonGoalCatalog.HasCompleteDarknessFallsCatalog;
            eRealm owner = ProtectedRealm(zone.ZoneRegion.ID, zone.ID);
            return owner == eRealm.None || owner == realm;
        }

        private static bool IsZoneAccessible(eRealm realm, Zone zone, ushort currentRegion) =>
            IsZoneAccessible(realm, zone);

        private static bool IsRegionEdgeAccessible(eRealm realm, ushort sourceRegion, ushort targetRegion) =>
            AutonomousDarknessFallsPolicy.CanUseRegionEdge(realm, sourceRegion, targetRegion, DFEnterJumpPoint.CanRealmEnter);

        private static bool IsRegionPointAccessible(eRealm realm, ushort regionId, int x, int y)
        {
            Region region = WorldMgr.GetRegion(regionId);
            if (region == null || !AutonomousCapnBryGoalCatalog.IsClassicOrShroudedIslesExpansion(region.Expansion))
                return false;
            Zone zone = region.GetZone(x, y) ?? region.Zones.FirstOrDefault();
            return IsZoneAccessible(realm, zone);
        }

        // An exit of the region the bot already stands in is always usable (the realm row, portal-row and target
        // checks still apply). Run 4 (2026-10-14): 77 bots saved inside Summoner's Hall after a raid logged in there,
        // found no usable crossing (the hall is no ordinary-goal zone) and stood still until the 15-minute rescue.
        private static bool IsCrossingSourceAccessible(eRealm realm, ushort currentRegion, DbZonePoint point) =>
            AutonomousDarknessFallsPolicy.CanEvacuateThroughHomeExit(realm, currentRegion, point) ||
            point.SourceRegion == currentRegion && WorldMgr.GetRegion(currentRegion) is { } here &&
                AutonomousCapnBryGoalCatalog.IsClassicOrShroudedIslesExpansion(here.Expansion) ||
            IsRegionPointAccessible(realm, point.SourceRegion, point.SourceX, point.SourceY);

        private bool RetireStaleDarknessFallsGoalAndEvacuate(GameBot bot)
        {
            if (AutonomousDungeonGoalCatalog.HasCompleteDarknessFallsCatalog ||
                AutonomousRealmRaid.GetView(bot.Group) != null)
                return false;

            if (_groupDirective?.IsDynamic == true &&
                _groupDirective.ObjectiveKind == eAutonomousObjectiveKind.GroupPve &&
                _groupDirective.Camp != null &&
                AutonomousDarknessFallsPolicy.MustRetireOrdinaryGoal(_groupDirective.Camp.RegionId, false))
            {
                AutonomousBotGroupCoordinator.RejectUnreachableCamp(bot, _groupDirective.Camp.Id,
                    "Darkness Falls ordinary-goal certificate is unavailable");
                _groupDirective = AutonomousBotGroupCoordinator.Pulse(bot);
            }
            if (_camp != null && AutonomousDarknessFallsPolicy.MustRetireOrdinaryGoal(_camp.RegionId, false))
                AbandonCamp(bot, "Darkness Falls ordinary-goal certificate is unavailable");

            return bot.CurrentRegionID == AutonomousDarknessFallsPolicy.RegionId &&
                EvacuateUncertifiedDarknessFalls(bot);
        }

        private bool EvacuateUncertifiedDarknessFalls(GameBot bot)
        {
            DbZonePoint ownExit = ZonePoints().FirstOrDefault(point =>
                AutonomousDarknessFallsPolicy.CanEvacuateThroughHomeExit(bot.Realm,
                    bot.CurrentRegionID, point));
            if (ownExit == null)
            {
                bot.StopMoving();
                SetStatus(bot, "Holding inside Darkness Falls", "Reach own realm exit",
                    "No authoritative home-realm exit is available; no other faction portal will be used");
                return true;
            }

            int distance = Distance(bot.X, bot.Y, ownExit.SourceX, ownExit.SourceY);
            if (AtRegionCrossing(bot, ownExit, distance))
            {
                bot.StopMovingOnPath();
                bot.StopMoving();
                if (AutonomousZonePointArrival.TryResolve(ownExit, out Vector3 arrival) &&
                    bot.MoveTo(ownExit.TargetRegion, (int)arrival.X, (int)arrival.Y,
                        (int)arrival.Z, ownExit.TargetHeading))
                {
                    _nextDarknessFallsEvacuationProbeTick = 0;
                    _lastDarknessFallsEvacuationProgressTick = 0;
                    ResetRouteOrderState();
                    AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Movement);
                    SetStatus(bot, "Left Darkness Falls", "Return to own realm",
                        "Used the authoritative home-side exit after the ordinary-goal proof closed");
                }
                return true;
            }

            long now = GameLoop.GameLoopTime;
            if (bot.IsCasting || bot.IsCrowdControlled || bot.IsRecoveryResting)
                return true;
            if (_lastDarknessFallsEvacuationProgressTick == 0 && bot.IsMoving)
                bot.StopMoving(); // Discard a saved goal's old route first.
            Vector3 current = new(bot.X, bot.Y, bot.Z);
            if (bot.IsMoving)
            {
                if (_lastDarknessFallsEvacuationProgressTick == 0 ||
                    Vector3.DistanceSquared(current, _lastDarknessFallsEvacuationPosition) >= 96 * 96)
                {
                    _lastDarknessFallsEvacuationPosition = current;
                    _lastDarknessFallsEvacuationProgressTick = now;
                    return true;
                }
                if (now - _lastDarknessFallsEvacuationProgressTick < 12_000)
                    return true;
                // Replot only after a real stall. Never relocate through a
                // wall or accept a partial corridor as an evacuation shortcut.
                bot.StopMoving();
            }
            if (now < _nextDarknessFallsEvacuationProbeTick)
                return true;

            Vector3 target = new(ownExit.SourceX, ownExit.SourceY, ownExit.SourceZ);
            IPathfindingMgr nav = PathfindingProvider.Instance;
            Zone sourceZone = bot.CurrentZone;
            Zone targetZone = bot.CurrentRegion?.GetZone(ownExit.SourceX, ownExit.SourceY);
            Span<WrappedPathfindingNode> nodes = stackalloc WrappedPathfindingNode[256];
            bool safe = nav.IsAvailable && sourceZone != null && sourceZone == targetZone &&
                nav.HasNavmesh(sourceZone) &&
                AutonomousDarknessFallsNavigation.MayQueueOwnExitGroundPath(bot.Realm,
                    nav.GetPathStraight(sourceZone, current, target, nav.DefaultFilters, nodes),
                    nodes, current, target);
            if (!safe)
            {
                bot.StopMoving();
                _nextDarknessFallsEvacuationProbeTick = now + 15_000;
                SetStatus(bot, "Holding inside Darkness Falls", "Reach own realm exit",
                    "No complete walk-only route to the home exit is proven; avoiding partial paths and cliff jumps");
                return true;
            }

            bot.ForcePathReplot();
            bot.PathTo(target, bot.MaxSpeed);
            _nextDarknessFallsEvacuationProbeTick = now + 3_000;
            _lastDarknessFallsEvacuationPosition = current;
            _lastDarknessFallsEvacuationProgressTick = now;
            SetStatus(bot, "Leaving Darkness Falls", "Return to own realm",
                $"Walking to the home-side exit; {distance:N0} units remain");
            return true;
        }

        public static eRealm ProtectedRealm(ushort regionId, ushort zoneId)
        {
            if (regionId == 1)
                return zoneId is 11 or 12 or 14 or 15 ? eRealm.None : eRealm.Albion;
            if (regionId == 100)
                return zoneId is 111 or 112 or 113 or 115 ? eRealm.None : eRealm.Midgard;
            if (regionId == 200)
                return zoneId is 210 or 211 or 212 or 214 ? eRealm.None : eRealm.Hibernia;
            if (regionId is 10 or 20 or 21 or 22 or 23 or 24 or 50 or 51 or 60 or 61 or 62)
                return eRealm.Albion;
            if (regionId is 101 or 125 or 126 or 127 or 128 or 129 or 150 or 151 or 160 or 161)
                return eRealm.Midgard;
            if (regionId is 180 or 181 or 190 or 191 or 192 or 193 or 194 or 201 or 220 or 221 or 222 or 223 or 224)
                return eRealm.Hibernia;
            return eRealm.None;
        }

        /// <summary>
        /// A camp in a realm's classic zones (Albion, Midgard, Hibernia outside
        /// their old frontier zones) or in a classic dungeon. Shrouded Isles, the
        /// frontier zones, New Frontiers, the battlegrounds and the shared frontier
        /// dungeons are not classic, but three Shrouded Isles dungeons weigh as
        /// classic ones (owner 2026-10-27): Avalon City, Trollheim and Tur Suil.
        /// </summary>
        internal static bool IsClassicCamp(ushort regionId, bool isDungeon, bool isFrontier) =>
            !isFrontier && (isDungeon
                ? WorldMgr.GetRegion(regionId)?.Expansion == 1 || regionId is 50 or 150 or 190
                : regionId is 1 or 100 or 200);

        private static bool IsFrontierZone(ushort regionId, ushort zoneId) =>
            AutonomousDungeonPolicy.IsSharedFrontierDungeon(regionId) ||
            regionId == 1 && zoneId is 11 or 12 or 14 or 15 ||
            regionId == 100 && zoneId is 111 or 112 or 113 or 115 ||
            regionId == 200 && zoneId is 210 or 211 or 212 or 214;

        private static bool IsInFrontier(GameLiving bot) =>
            bot?.CurrentZone != null && IsFrontierZone(bot.CurrentRegionID, bot.CurrentZone.ID);

        /// <summary>Where the RvR planning looks for enemies and relic carriers: the frontier maps, not their dungeons.</summary>
        private static bool IsInRvrFrontier(GameLiving bot) =>
            IsInFrontier(bot) && AutonomousDungeonPolicy.IsRvrFrontierRegion(bot.CurrentRegionID);

        private static bool IsInFrontier(GamePlayer player) =>
            player?.CurrentZone != null && IsFrontierZone(player.CurrentRegionID, player.CurrentZone.ID);

        private static bool IsSafeArea(GameObject obj)
        {
            List<IArea> areas = obj?.CurrentZone?.GetAreasOfSpot(obj);
            if (areas == null) return false;
            for (int i = 0; i < areas.Count; i++)
                if (areas[i] is AbstractArea area && (area.IsSafeArea || area is Area.BindArea)) return true;
            return false;
        }

        private static bool IsFrontierRegionPoint(ushort regionId, int x, int y)
        {
            Region region = WorldMgr.GetRegion(regionId);
            Zone zone = region?.GetZone(x, y);
            return zone != null && IsFrontierZone(regionId, zone.ID);
        }

        private static eRealm OpposingRealmFor(eRealm realm) => realm switch
        {
            eRealm.Albion => eRealm.Midgard,
            eRealm.Midgard => eRealm.Hibernia,
            _ => eRealm.Albion,
        };

        private static HashSet<ushort> ReachableRegions(eRealm realm, ushort startRegion)
        {
            var seen = new HashSet<ushort> { startRegion };
            var queue = new Queue<ushort>();
            queue.Enqueue(startRegion);
            DbZonePoint[] points = ZonePoints();
            while (queue.Count > 0)
            {
                ushort region = queue.Dequeue();
                foreach (DbZonePoint point in points.Where(point => point.SourceRegion == region &&
                                                                    (point.Realm == 0 || point.Realm == (ushort)realm) &&
                                                                    AutonomousDarknessFallsPolicy.CanUsePortalRow(realm, point) &&
                                                                    IsRegionEdgeAccessible(realm, point.SourceRegion, point.TargetRegion) &&
                                                                    IsCrossingSourceAccessible(realm, startRegion, point) &&
                                                                    IsRegionPointAccessible(realm, point.TargetRegion, point.TargetX, point.TargetY)))
                {
                    if (seen.Add(point.TargetRegion))
                        queue.Enqueue(point.TargetRegion);
                }
            }
            return seen;
        }

        private static DbZonePoint FindNextCrossing(GameBot bot, ushort targetRegion, int targetX, int targetY)
        {
            return FindNextCrossing(bot.Realm, bot.CurrentRegionID, targetRegion, targetX, targetY, bot);
        }

        private static DbZonePoint FindNextCrossing(eRealm realm, ushort currentRegion, ushort targetRegion, int targetX, int targetY) =>
            FindNextCrossing(realm, currentRegion, targetRegion, targetX, targetY, null);

        private static DbZonePoint FindNextCrossing(eRealm realm, ushort currentRegion, ushort targetRegion,
            int targetX, int targetY, GameBot quarantineBot)
        {
            DbZonePoint[] points = ZonePoints()
                .Where(point => IsAuthoritativeZonePointEdge(point) &&
                                AutonomousDungeonGoalCatalog.CanUseEntrance(point, targetRegion, targetX, targetY) &&
                                !AutonomousRvrDungeonGuard.ExcludesEdge(quarantineBot, point) &&
                                (point.Realm == 0 || point.Realm == (ushort)realm) &&
                                AutonomousDarknessFallsPolicy.CanUsePortalRow(realm, point) &&
                                IsRegionEdgeAccessible(realm, point.SourceRegion, point.TargetRegion) &&
                                IsCrossingSourceAccessible(realm, currentRegion, point) &&
                                IsRegionPointAccessible(realm, point.TargetRegion, point.TargetX, point.TargetY))
                .ToArray();

            DbZonePoint direct = points.Where(point => point.SourceRegion == currentRegion &&
                                                       (quarantineBot == null || !IsZonePointQuarantined(quarantineBot, point)) &&
                                                       point.TargetRegion == targetRegion)
                .OrderBy(point => DistanceSquared(point.TargetX, point.TargetY, targetX, targetY) +
                                  (quarantineBot == null ? 0 :
                                      DistanceSquared(point.SourceX, point.SourceY, quarantineBot.X, quarantineBot.Y)))
                .FirstOrDefault();
            if (direct != null)
                return direct;

            var previous = new Dictionary<ushort, DbZonePoint>();
            var seen = new HashSet<ushort> { currentRegion };
            var queue = new Queue<ushort>();
            queue.Enqueue(currentRegion);
            while (queue.Count > 0)
            {
                ushort region = queue.Dequeue();
                IEnumerable<DbZonePoint> outgoing = points.Where(point => point.SourceRegion == region &&
                    (quarantineBot == null || region != currentRegion || !IsZonePointQuarantined(quarantineBot, point)));
                if (quarantineBot != null && region == currentRegion)
                {
                    outgoing = outgoing.OrderBy(point =>
                        DistanceSquared(point.SourceX, point.SourceY, quarantineBot.X, quarantineBot.Y) +
                        DistanceSquared(point.TargetX, point.TargetY, targetX, targetY));
                }
                foreach (DbZonePoint edge in outgoing)
                {
                    if (!seen.Add(edge.TargetRegion))
                        continue;
                    previous[edge.TargetRegion] = edge;
                    if (edge.TargetRegion == targetRegion)
                    {
                        DbZonePoint first = edge;
                        while (first.SourceRegion != currentRegion && previous.TryGetValue(first.SourceRegion, out DbZonePoint prior))
                            first = prior;
                        return first;
                    }
                    queue.Enqueue(edge.TargetRegion);
                }
            }
            return null;
        }

        internal static IReadOnlyList<DbZonePoint> RealmEventCrossings() => ZonePoints();

        private static DbZonePoint[] ZonePoints()
        {
            if (_zonePoints != null)
                return _zonePoints;
            lock (ZonePointLock)
            {
                _zonePoints ??= DOLDB<DbZonePoint>.SelectAllObjects()
                    .Where(IsAuthoritativeZonePointEdge)
                    .ToArray();
                return _zonePoints;
            }
        }

        /// <summary>Pure validation seam for DB-backed portal/zone-point edges.</summary>
        public static bool IsAuthoritativeZonePointEdge(DbZonePoint point) =>
            point != null && point.SourceRegion != 0 && point.TargetRegion != 0 &&
            point.SourceRegion != point.TargetRegion;

        public static string ZonePointQuarantineKey(long botId, ushort sourceRegion, ushort sourceZone,
            ushort targetRegion, int pointId) =>
            $"{botId}:{sourceRegion}:{sourceZone}:{targetRegion}:{pointId}";

        private static string ZonePointKey(GameBot bot, DbZonePoint point)
        {
            if (point == null || bot == null)
                return string.Empty;
            long botId = bot.DatabaseID > 0 ? bot.DatabaseID : bot.ObjectID;
            return ZonePointQuarantineKey(botId, point.SourceRegion,
                bot.CurrentZone?.ID ?? 0, point.TargetRegion, point.Id);
        }

        private static bool IsZonePointQuarantined(GameBot bot, DbZonePoint point)
        {
            string key = ZonePointKey(bot, point);
            if (key.Length == 0 || !FailedZonePointUntil.TryGetValue(key, out long until))
                return false;
            if (until > GameLoop.GameLoopTime)
                return true;
            FailedZonePointUntil.TryRemove(key, out _);
            return false;
        }

        private bool TryRepairNavigationFloor(GameBot bot)
        {
            var nav = PathfindingProvider.Instance;
            Vector3 current = new(bot.X, bot.Y, bot.Z);
            if (bot.InCombat || bot.IsAttacking || bot.IsCasting || bot.IsOnStableMasterRoute ||
                (bot.Brain as BotBrain)?.HasAggro == true ||
                !AutonomousRouteHotspotRepair.IsKnownFloorDriftArea(bot.CurrentRegionID, current, out _) ||
                AutonomousNavigationSurface.TryFloor(nav, bot.CurrentZone, current, out _) ||
                !AutonomousRouteHotspotRepair.TryResolveFloor(nav, bot.CurrentZone, bot.CurrentRegionID, current, out var floor))
                return false;
            bot.StopMovingOnPath();
            bot.StopMoving();
            if (!bot.MoveInRegion(bot.CurrentRegionID, (int)Math.Round(floor.X), (int)Math.Round(floor.Y),
                    (int)Math.Round(floor.Z), bot.Heading, true)) return false;
            bot.TryConsumeAutonomousPathFailure(out _, out _);
            bot.ForcePathReplot();
            ResetRouteOrderState();
            Log.Info($"AUTONOMOUS_ROUTE_FLOOR_CORRECTION bot={bot.Name} region={bot.CurrentRegionID} from={current} to={floor}");
            return true;
        }

        private bool TryRecoverDisconnectedServiceApproach(GameBot bot)
        {
            GameNPC service = _serviceNpc ?? _trainingTrainer;
            if (bot == null || service?.ObjectState != GameObject.eObjectState.Active ||
                service.CurrentRegionID != bot.CurrentRegionID || service.CurrentZone == null ||
                Distance(bot.X, bot.Y, service.X, service.Y) > 12_000)
                return false;

            IPathfindingMgr nav = PathfindingProvider.Instance;
            Vector3 safe;
            bool resolved = AutonomousRouteHotspotRepair.TryResolveJordheimServiceApproach(nav,
                service.CurrentZone, bot.CurrentRegionID, new(bot.X, bot.Y, bot.Z),
                new(service.X, service.Y, service.Z), Math.Max(32, GS.ServerProperties.Properties.WORLD_PICKUP_DISTANCE), out safe);
            if (!resolved)
                resolved = AutonomousRendezvousNavigation.TryChoosePoint(nav, service.CurrentZone,
                    new(service.X, service.Y, service.Z), out safe);
            if (!nav.HasNavmesh(service.CurrentZone) || !resolved ||
                Vector2.Distance(new(safe.X, safe.Y), new(service.X, service.Y)) > 420)
                return false;

            ushort region = bot.CurrentRegionID;
            int oldX = bot.X, oldY = bot.Y, oldZ = bot.Z;
            bot.StopMovingOnPath();
            bot.StopMoving();
            if (!bot.MoveTo(region, (int)Math.Round(safe.X), (int)Math.Round(safe.Y),
                    (int)Math.Round(safe.Z), bot.Heading))
                return false;

            ResetRouteOrderState();
            AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Recovery);
            Log.Warn($"AUTONOMOUS_SERVICE_SURFACE_RECOVERY bot=\"{bot.Name}\" id={bot.DatabaseID} " +
                     $"service=\"{service.Name}\" from={region}:{oldX},{oldY},{oldZ} " +
                     $"to={region}:{bot.X},{bot.Y},{bot.Z}");
            return true;
        }

        private static void QuarantineZonePoint(GameBot bot, DbZonePoint point)
        {
            string key = ZonePointKey(bot, point);
            if (key.Length > 0)
                FailedZonePointUntil[key] = GameLoop.GameLoopTime + FailedZonePointQuarantineMilliseconds;
        }

        private bool TryRepairAuditedCrossingSource(GameBot bot, DbZonePoint crossing)
        {
            // Already inside the real activation radius: use the portal now,
            // instead of continually resetting a valid crossing for minor Z drift.
            if (bot != null && crossing != null && AtRegionCrossing(bot, crossing,
                    Distance(bot.X, bot.Y, crossing.SourceX, crossing.SourceY))) return false;
            if (bot?.CurrentRegion == null || crossing == null ||
                !AutonomousRouteHotspotRepair.TryResolveAuditedCrossingSource(
                    PathfindingProvider.Instance, bot.CurrentRegion, crossing,
                    new Vector3(bot.X, bot.Y, bot.Z), out Vector3 floor) ||
                Vector3.DistanceSquared(new Vector3(bot.X, bot.Y, bot.Z), floor) <= 4)
                return false;

            ushort region = bot.CurrentRegionID;
            int oldX = bot.X, oldY = bot.Y, oldZ = bot.Z;
            bot.StopMovingOnPath();
            bot.StopMoving();
            if (!bot.MoveTo(region, (int)Math.Round(floor.X), (int)Math.Round(floor.Y),
                    (int)Math.Round(floor.Z), bot.Heading))
                return false;

            bot.TryConsumeAutonomousPathFailure(out _, out _);
            bot.ForcePathReplot();
            ResetRouteOrderState();
            AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Recovery);
            bot.MarkAutonomousStateDirty();
            AutonomousBotStatusPersistence.Queue(bot);
            Log.Warn($"AUTONOMOUS_CROSSING_SOURCE_RECOVERY bot=\"{bot.Name}\" id={bot.DatabaseID} " +
                     $"edge={crossing.Id} from={region}:{oldX},{oldY},{oldZ} " +
                     $"to={region}:{bot.X},{bot.Y},{bot.Z} goal=\"{bot.PersistentRecord?.CurrentGoal}\"");
            return true;
        }

        /// <summary>
        /// Minutes on foot to a point, crossing by crossing, when the bot and every region on the way are classic (Albion,
        /// Midgard and Hibernia with their capitals and dungeons); 9999 otherwise, and for more than four crossings. The general
        /// estimate below counts only the first crossing and adds a flat six minutes for the rest, which makes a bot in Caer
        /// Sidi look as close to Camelot as one at its gate. Each leg is a straight line at the bot's top speed.
        /// </summary>
        public static double EstimateClassicTripMinutes(GameBot bot, ushort regionId, int x, int y)
        {
            const int MaximumCrossings = 4;
            double speed = Math.Max(1d, bot.MaxSpeed);
            ushort region = bot.CurrentRegionID;
            int px = bot.X, py = bot.Y;
            double units = 0;
            for (int crossings = 0; crossings <= MaximumCrossings; crossings++)
            {
                Region current = WorldMgr.GetRegion(region);
                if (current == null || current.Expansion != 1)
                    return 9999;
                if (region == regionId)
                    return (units + Distance(px, py, x, y)) / speed / 60d + crossings;
                DbZonePoint crossing = FindNextCrossing(bot.Realm, region, regionId, x, y);
                if (crossing == null)
                    return 9999;
                units += Distance(px, py, crossing.SourceX, crossing.SourceY);
                region = crossing.TargetRegion;
                px = crossing.TargetX;
                py = crossing.TargetY;
            }
            return 9999;
        }

        private static double EstimateTravelMinutes(GameBot bot, ushort regionId, int x, int y)
        {
            if (bot.CurrentRegionID == regionId)
                return Distance(bot.X, bot.Y, x, y) / Math.Max(1d, bot.MaxSpeed) / 60d;

            DbZonePoint crossing = FindNextCrossing(bot, regionId, x, y);
            if (crossing == null)
                return 9999;
            double firstLeg = Distance(bot.X, bot.Y, crossing.SourceX, crossing.SourceY) / Math.Max(1d, bot.MaxSpeed) / 60d;
            double finalBias = crossing.TargetRegion == regionId
                ? Distance(crossing.TargetX, crossing.TargetY, x, y) / Math.Max(1d, bot.MaxSpeed) / 60d
                : 6;
            return firstLeg + finalBias + 1;
        }

        /// <summary>
        /// EstimateTravelMinutes for many bots toward one point: the next
        /// region crossing depends only on realm and region, so it is resolved
        /// once per pair (without per-bot quarantine) and reused.
        /// </summary>
        public static double EstimateTravelMinutes(GameBot bot, ushort regionId, int x, int y,
            Dictionary<(eRealm Realm, ushort Region), DbZonePoint> crossings)
        {
            if (bot.CurrentRegionID == regionId)
                return Distance(bot.X, bot.Y, x, y) / Math.Max(1d, bot.MaxSpeed) / 60d;
            var key = (bot.Realm, bot.CurrentRegionID);
            if (!crossings.TryGetValue(key, out DbZonePoint crossing))
                crossings[key] = crossing = FindNextCrossing(bot.Realm, bot.CurrentRegionID, regionId, x, y);
            if (crossing == null)
                return 9999;
            double firstLeg = Distance(bot.X, bot.Y, crossing.SourceX, crossing.SourceY) / Math.Max(1d, bot.MaxSpeed) / 60d;
            double finalBias = crossing.TargetRegion == regionId
                ? Distance(crossing.TargetX, crossing.TargetY, x, y) / Math.Max(1d, bot.MaxSpeed) / 60d
                : 6;
            return firstLeg + finalBias + 1;
        }

        private static int Distance(int ax, int ay, int bx, int by) =>
            (int)Math.Sqrt(DistanceSquared(ax, ay, bx, by));

        public static bool IsRouteDestinationReached(Vector3 current, Vector3 destination, bool preciseArrival = false) =>
            preciseArrival ? Vector3.DistanceSquared(current, destination) <=
                AutonomousRendezvousAttendance.EndpointTolerance * AutonomousRendezvousAttendance.EndpointTolerance :
            Vector2.DistanceSquared(new(current.X, current.Y), new(destination.X, destination.Y)) <= 48 * 48 &&
            MathF.Abs(current.Z - destination.Z) <= 96;

        private static long DistanceSquared(int ax, int ay, int bx, int by)
        {
            long dx = (long)ax - bx;
            long dy = (long)ay - by;
            return dx * dx + dy * dy;
        }
    }
}
