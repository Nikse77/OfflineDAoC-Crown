using System;
using System.Linq;
using System.Numerics;
using DOL.AI.Brain;

namespace DOL.GS;

public sealed partial class AutonomousWorldBotController
{
    private string _keepTravelKey;
    private long _keepTravelGeometry, _keepTravelRetry;
    private int _keepTravelFailures, _keepTravelIndex;
    private Vector3 _keepPlanningOrigin;
    private Vector3? _keepTravelLastPosition;
    private Vector3[] _keepTravelPoints;
    private RvrPlanningNavigation _keepPlanning;
    private Vector3? _keepHop;
    private Vector3 _keepHopFor, _keepStallPosition, _keepStallAnchor;
    private long _keepStallSince, _keepTravelLastCall, _keepTravelCallGap;
    private int _keepTravelStalls;
    // Owner 2026-11-28: after the battleground's local gate/lord steps take over the last stretch,
    // the frontier keep route must not replan and pull the bot back to a different gate.
    private bool _keepTravelHandedOver;
    // Owner 2026-12-06: consecutive failed plans from one spot (AutonomousStrandedRecovery).
    private Vector3? _keepStrandedSpot;
    private int _keepStrandedFailures;

    private void HandOverKeepTravel() => _keepTravelHandedOver = true;

    /// <summary>
    /// Drops the keep route for a fresh plan. Owner 2026-12-08 (first relic raid, march on Dun Lamfhota): the shorter leg
    /// (<see cref="_keepHop"/>) belongs to the route that made it and goes with it. It was kept: after walking the detour
    /// round Dun Bolg the march leader replanned toward the same seam point, took the old hop, 4,000 units past where the
    /// detour began, walked the whole army back east to it, and the detour began again (three times, 10:21-10:25).
    /// </summary>
    private void ResetKeepTravelPlan()
    {
        _keepTravelPoints = null; _keepPlanning = null; _keepTravelIndex = 0;
        _keepTravelRetry = 0; _keepTravelFailures = 0;
        _keepStrandedSpot = null; _keepStrandedFailures = 0;
        _keepHop = null;
        _rvrApproachDestination = null;
        _rvrTravelWaypoint = null; _patrolDestination = null;
    }
    private void ResumeKeepTravel() => _keepTravelHandedOver = false;

    private static long KeepTravelGeometry(Region region, Zone destination, string targetId)
    {
        // A distant border door opening must not restart every defender's job.
        // Intermediate cached queries carry their own zone revision instead.
        long stamp = NavigationGeometryRevision.Read(destination);
        // Ownership can change permission to traverse a closed friendly gate.
        foreach (var keep in GameServer.KeepManager.GetKeepsOfRegion(region.ID))
        {
            stamp = unchecked(stamp * 31 + keep.KeepID * 7 + (int)keep.Realm);
            if ($"rvr-keep-{keep.KeepID}" != targetId) continue;
            foreach (var door in keep.Doors.Values)
                stamp = unchecked(stamp * 31 + (int)door.State * 7 + (door.IsAlive ? 1 : 0));
        }
        return stamp;
    }

    /// <returns>True while planning/travelling/waiting. False only at the proved
    /// endpoint, so existing combat and patrol decisions retain control there.</returns>
    private bool FollowKeepTravel(GameBot bot, CampDestination destination)
    {
        if (_keepTravelHandedOver && !BattlegroundBrackets.IsBattlegroundRegion(bot.CurrentRegionID))
            _keepTravelHandedOver = false;
        if (_keepTravelHandedOver) return false;
        long now = GameLoop.GameLoopTime;
        _keepTravelCallGap = _keepTravelLastCall == 0 ? 0 : now - _keepTravelLastCall;
        _keepTravelLastCall = now;
        Vector3 current = new(bot.X, bot.Y, bot.Z);
        string key = $"{bot.PersistentRecord?.ObjectiveAssignmentId}:{bot.CurrentRegionID}:{bot.Realm}:{destination.Id}:{destination.X}:{destination.Y}:{destination.Z}";
        long geometry = KeepTravelGeometry(bot.CurrentRegion, bot.CurrentRegion.GetZone(destination.X,destination.Y),destination.Id);
        if (_keepTravelKey != key || _keepTravelGeometry != geometry ||
            _keepTravelLastPosition.HasValue && Vector3.DistanceSquared(current, _keepTravelLastPosition.Value) > 8000 * 8000 ||
            _keepTravelPoints != null && _keepTravelIndex >= _keepTravelPoints.Length && Vector3.DistanceSquared(current, _keepTravelPoints[^1]) > 650 * 650 ||
            _keepPlanning != null && Vector3.DistanceSquared(current, _keepPlanningOrigin) > 96 * 96)
        {
            _keepTravelKey = key; _keepTravelGeometry = geometry;
            ResetKeepTravelPlan();
        }
        _keepTravelLastPosition = current;
        if (_keepTravelPoints == null)
        {
            if (now < _keepTravelRetry) return true;
            if (_keepPlanning == null)
            {
                // Cancel only the obsolete travel order. Otherwise a redirected
                // roamer moves the search origin every slice and never finishes.
                bot.StopMovingOnPath(); bot.StopMoving();
                _keepPlanningOrigin = current;
                _keepPlanning = new RvrPlanningNavigation(AutonomousKeepApproachNavigation.ForRealm(
                    PathfindingProvider.Instance, bot.CurrentRegion, bot.Realm));
            }
            _keepPlanning.BeginSlice();
            var planningWork = _keepPlanning;
            string failure = "No connected exterior route";
            bool plannerLimit = false;
            try
            {
                if (TryResolveKeepTravelApproach(bot, destination, _keepPlanning, _keepPlanningOrigin, out var endpoint) &&
                    RvrKeepRoute.TryBuild(bot.CurrentRegion, _keepPlanning, bot.Realm, _keepPlanningOrigin, endpoint, out var steps))
                {
                    _keepTravelPoints = steps; _keepTravelIndex = 0;
                    _rvrApproachDestination = endpoint;
                    _keepPlanning = null; _keepTravelFailures = 0;
                    _keepStrandedSpot = null; _keepStrandedFailures = 0;
                }
            }
            catch (RvrPlanningNavigation.Yield)
            {
                _keepTravelRetry = now + 250;
                if (bot.Brain is BotBrain brain) brain.ThinkInterval = 250;
                SetRvrStatus(bot, "Planning keep route", destination.MonsterName,
                    "Continuing a bounded route search; combat remains responsive");
                return true;
            }
            catch (RvrPlanningNavigation.Limit) { failure = "Bounded route-work limit reached"; plannerLimit = true; }
            finally
            {
                // Charge only work actually spent planning. Combat, casting,
                // transport and background AI cadence must not consume the
                // search's time allowance and discard a valid partial route.
                planningWork.EndSlice();
            }
            if (_keepTravelPoints == null)
            {
                int queries = _keepPlanning.Queries;
                _keepPlanning = null;
                // Owner 2026-12-06: Maela (leader of hibernia-06f74b-293) retried rvr-roam-103 from the same spot west of Dun nGed
                // for good, two queries each time, and nothing below ever moved her. The third failed plan in a row from one spot
                // releases the bot as a casualty (a leader hands the role on first); it is not killed. The first two failures each
                // step onto the nearest floor below, so the release comes only after two floor steps have failed. The series stays
                // anchored where it began and the floor steps (up to 768 units) do not break it; a search cut short by its work
                // limit proves nothing about the ground and is not counted (2026-12-06 review).
                _keepStrandedFailures = AutonomousStrandedRecovery.CountFailure(_keepStrandedSpot, current, _keepStrandedFailures, plannerLimit);
                _keepStrandedSpot = AutonomousStrandedRecovery.Anchor(_keepStrandedSpot, current, _keepStrandedFailures, plannerLimit);
                if (AutonomousStrandedRecovery.MustRelease(_keepStrandedFailures) &&
                    TryReleaseStrandedKeepTraveller(bot, destination, current, failure))
                    return true;
                // Owner 2026-11-20: standing a little above the mesh (a steep slope, 60-130 units off the floor) no route can
                // start, and the retries below repeated for minutes from the same spot (Eirikarrik, Sigearulf: one query each).
                // Step onto the nearest real floor, as the route recovery does (AUTONOMOUS_FLOOR_STEP), and plan again at once.
                // Owner 2026-12-06: nothing within 300, then within 768 (the radius the stuck watchdog calls the void).
                if ((AutonomousNavigationSurface.TryNearestWalkableFloor(PathfindingProvider.Instance, bot.CurrentZone, current,
                         AutonomousStrandedRecovery.NearFloorRadius, out Vector3 floorStep) ||
                     AutonomousNavigationSurface.TryNearestWalkableFloor(PathfindingProvider.Instance, bot.CurrentZone, current,
                         AutonomousStrandedRecovery.WideFloorRadius, out floorStep)) &&
                    bot.MoveInRegion(bot.CurrentRegionID, (int)floorStep.X, (int)floorStep.Y, (int)floorStep.Z, bot.Heading, true))
                {
                    Log.Info($"AUTONOMOUS_FLOOR_STEP bot={bot.Name} id={bot.DatabaseID} region={bot.CurrentRegionID} " +
                             $"from={(int)current.X},{(int)current.Y},{(int)current.Z} to={(int)floorStep.X},{(int)floorStep.Y},{(int)floorStep.Z} " +
                             $"distance={Vector2.Distance(new(current.X, current.Y), new(floorStep.X, floorStep.Y)):0} caller=KeepTravel");
                    _keepTravelRetry = 0;
                    return true;
                }
                _keepTravelFailures = Math.Min(4, _keepTravelFailures + 1);
                _keepTravelRetry = now + _keepTravelFailures * 30_000 + Math.Abs(bot.DatabaseID % 3000);
                bot.StopMovingOnPath(); bot.StopMoving();
                SetRvrStatus(bot, "Keep route retry", destination.MonsterName,
                    $"{failure}; retaining the siege and backing off before retrying");
                // Owner 2026-11-01: the first failure already gives the keep up for the whole force (see ReportUnreachable).
                if (destination.Id.StartsWith("rvr-keep-", StringComparison.Ordinal))
                    AutonomousRvrEventLayer.ReportUnreachable(bot.TempProperties.GetProperty<string>("RvrEventForce") ?? $"rvr-{bot.DatabaseID}",
                        destination.Id, now);
                Log.Warn($"RVR_KEEP_ROUTE_FAILED bot=\"{bot.Name}\" id={bot.DatabaseID} realm={GlobalConstants.RealmToName(bot.Realm)} " +
                    $"target=\"{destination.Id}\" region={bot.CurrentRegionID} from={current} queries={queries} " +
                    $"reason=\"{failure}\" retryMs={_keepTravelRetry-now}");
                return true;
            }
        }
        // Retain the existing attacker's optional real stable journey. The
        // horse still owns movement exclusively; replan from its real arrival.
        if (_keepTravelIndex == 0 &&
            IsInFrontier(bot) && Vector2.Distance(new(current.X,current.Y),
                new(_keepTravelPoints[^1].X,_keepTravelPoints[^1].Y)) > 650 &&
            TryBeginFasterStableRoute(bot,_keepTravelPoints[^1],destination.ZoneName))
        {
            _keepTravelKey = null; _keepTravelPoints = null;
            return true;
        }
        while (_keepTravelIndex < _keepTravelPoints.Length &&
            Vector3.DistanceSquared(current, _keepTravelPoints[_keepTravelIndex]) <= 80 * 80)
            _keepTravelIndex++;
        if (_keepTravelIndex >= _keepTravelPoints.Length)
        {
            _rvrApproachDestination = _keepTravelPoints[^1];
            return false;
        }
        Vector3 next = _keepTravelPoints[_keepTravelIndex];
        if (HandleKeepTravelStall(bot, destination, current, next, now))
            return true;
        Vector3 leg = KeepTravelLeg(bot, current, next);
        var zone = bot.CurrentRegion.GetZone((int)next.X, (int)next.Y);
        if (zone != bot.CurrentZone && _keepTravelIndex > 0 &&
            Vector3.DistanceSquared(current, next) <= 256 * 256)
        {
            // Only the explicit inside/outside pair of an already-proved seam.
            // No teleport, wall shortcut, or fresh cross-region chord.
            if (!bot.IsMoving) bot.WalkTo(next, bot.MaxSpeed);
        }
        // The next leg starts at once: a moving bot kept its old order, so it walked into the waypoint it had just
        // reached, stopped there and waited for its next AI turn (2.6-4.2 s) at every waypoint of the march (run 22:
        // 255 kept orders in five minutes).
        else if (!IssuePath(bot, leg, preciseArrival: leg == next, retargetWhileMoving: true))
        {
            _keepHop = null;
            _keepTravelPoints = null; _keepPlanning = null;
            _keepTravelRetry = now + 30_000;
            return true;
        }
        SetRvrStatus(bot, "Traveling to keep", destination.MonsterName,
            $"Following validated road segment {_keepTravelIndex+1}/{_keepTravelPoints.Length}" +
            (leg == next ? string.Empty : " in a shorter leg"));
        return true;
    }

    /// <summary>
    /// Owner 2026-12-06: the keep traveller that failed to plan from the same spot <see cref="AutonomousStrandedRecovery.FailuresBeforeRelease"/>
    /// times in a row is released as a casualty (GameBot.RecoverStrandedAsRelease: succession first, release point, waiting
    /// state; no death). False when it could not be moved: the ordinary back-off retry goes on.
    /// </summary>
    private bool TryReleaseStrandedKeepTraveller(GameBot bot, CampDestination destination, Vector3 current, string failure)
    {
        ushort region = bot.CurrentRegionID;
        int failures = _keepStrandedFailures;
        if (!bot.RecoverStrandedAsRelease(out bool wasLeader, out GameBot successor))
            return false;
        Log.Warn($"RVR_STRANDED_RELEASED bot=\"{bot.Name}\" id={bot.DatabaseID} realm={GlobalConstants.RealmToName(bot.Realm)} " +
                 $"target=\"{destination.Id}\" from={region}:{(int)current.X},{(int)current.Y},{(int)current.Z} " +
                 $"to={bot.CurrentRegionID}:{bot.X},{bot.Y},{bot.Z} failures={failures} reason=\"{failure}\" " +
                 $"wasLeader={wasLeader} successor=\"{successor?.Name ?? "none"}\"");
        _keepStrandedSpot = null; _keepStrandedFailures = 0;
        _keepTravelKey = null; _keepTravelPoints = null; _keepPlanning = null;
        _keepTravelIndex = 0; _keepTravelRetry = 0; _keepTravelFailures = 0;
        _keepHop = null; _rvrApproachDestination = null; _rvrTravelWaypoint = null; _patrolDestination = null;
        return true;
    }

    /// <summary>Diagnostics: the movement-speed debuff on the bot - 0 none, below 99 a snare, 99 or more a root.</summary>
    private static int SpeedDebuffValue(GameBot bot) =>
        EffectListService.GetEffectOnTarget(bot, eEffect.MovementSpeedDebuff) is ECSGameSpellEffect { SpellHandler.Spell: { } spell }
            ? (int)spell.Value : 0;

    /// <summary>Very long same-zone legs are walked in navmesh-proven chunks.</summary>
    private Vector3 KeepTravelLeg(GameBot bot, Vector3 current, Vector3 next)
    {
        if (_keepHop.HasValue && (_keepHopFor != next || Vector3.DistanceSquared(current, _keepHop.Value) <= 300 * 300))
            _keepHop = null;
        if (_keepHop.HasValue)
            return _keepHop.Value;
        Zone zone = bot.CurrentZone;
        if (!KeepTravelStallPolicy.NeedsShorterLeg(current, next) || zone == null ||
            bot.CurrentRegion.GetZone((int)next.X, (int)next.Y) != zone ||
            !KeepTravelStallPolicy.TryShorterLeg(PathfindingProvider.Instance, zone, current, next, out Vector3 hop))
            return next;
        _keepHop = hop;
        _keepHopFor = next;
        return hop;
    }

    /// <summary>
    /// A keep traveller with no progress for a minute replans from where it stands
    /// in a shorter leg; three stalls at one spot release the siege job and back off
    /// instead of idling until the 15-minute watchdog sends the bot home.
    /// </summary>
    private bool HandleKeepTravelStall(GameBot bot, CampDestination destination, Vector3 current, Vector3 next, long now)
    {
        // Owner 2026-11-04: a bot that was busy elsewhere (the column closing up, a fight, a cure) and was not asked to travel
        // for a while has not stalled: the stall clock starts again (run of 2026-11-04, four bots at Caer Benowyc "stalled" after
        // 113 seconds with no travel turn at all).
        if (_keepStallSince == 0 || KeepTravelStallPolicy.TravelPausedTooLong(_keepTravelCallGap) ||
            Vector3.DistanceSquared(current, _keepStallPosition) >
                KeepTravelStallPolicy.StallRadius * KeepTravelStallPolicy.StallRadius)
        {
            _keepStallPosition = current;
            _keepStallSince = now;
            return false;
        }
        if (!KeepTravelStallPolicy.IsStalled(now - _keepStallSince, bot.InCombat || bot.IsAttacking || bot.IsCasting,
                bot.IsOnStableMasterRoute))
            return false;

        _keepTravelStalls = _keepTravelStalls > 0 && KeepTravelStallPolicy.SameSpot(_keepStallAnchor, current)
            ? _keepTravelStalls + 1 : 1;
        if (_keepTravelStalls == 1)
            _keepStallAnchor = current;
        long stillMilliseconds = now - _keepStallSince;
        _keepStallSince = now;
        _keepHop = null;
        // Diagnostics only (2026-11-04): why did a bot with a valid navmesh route stand still?
        // gapMs = time since the previous travel turn (a long gap means the bot was busy elsewhere, not stalled);
        // hop = whether a shorter leg could be planned from here.
        Zone legZone = bot.CurrentZone;
        string hopProbe = legZone == null || bot.CurrentRegion.GetZone((int)next.X, (int)next.Y) != legZone ? "other-zone"
            : KeepTravelStallPolicy.TryShorterLeg(PathfindingProvider.Instance, legZone, current, next, out Vector3 probe)
                ? $"{(int)probe.X},{(int)probe.Y},{(int)probe.Z}" : "none";
        Log.Warn($"RVR_KEEP_TRAVEL_STALL bot=\"{bot.Name}\" id={bot.DatabaseID} realm={GlobalConstants.RealmToName(bot.Realm)} target=\"{destination.Id}\" " +
                 $"region={bot.CurrentRegionID} from={(int)current.X},{(int)current.Y},{(int)current.Z} " +
                 $"next={(int)next.X},{(int)next.Y},{(int)next.Z} segment={_keepTravelIndex + 1}/{_keepTravelPoints?.Length ?? 0} " +
                 $"moving={bot.IsMoving} stalls={_keepTravelStalls} stillMs={stillMilliseconds} gapMs={_keepTravelCallGap} " +
                 $"alive={bot.IsAlive} stunned={bot.IsStunned} mezzed={bot.IsMezzed} speedDebuff={SpeedDebuffValue(bot)} sitting={bot.IsSitting} speed={bot.CurrentSpeed}/{bot.MaxSpeed} " +
                 $"distance={(int)Vector3.Distance(current, next)} hop={hopProbe} phase=\"{bot.PersistentRecord?.ObjectivePhase}\"");
        bot.StopMovingOnPath();
        bot.StopMoving();
        bot.ForcePathReplot();
        ResetRouteOrderState();
        if (_keepTravelStalls >= KeepTravelStallPolicy.StallsBeforeBackoff)
        {
            _keepTravelStalls = 0;
            _keepTravelPoints = null;
            _keepPlanning = null;
            _keepTravelRetry = now + KeepTravelStallPolicy.BackoffMilliseconds;
            if (_siegeJobKeep != null)
                ReleaseSiegeJob(bot);
            SetRvrStatus(bot, "Keep route stalled", destination.MonsterName,
                "No progress at the same spot three times; replanning after a short back-off");
            return true;
        }
        Zone zone = bot.CurrentZone;
        if (zone != null && bot.CurrentRegion.GetZone((int)next.X, (int)next.Y) == zone &&
            KeepTravelStallPolicy.TryShorterLeg(PathfindingProvider.Instance, zone, current, next, out Vector3 hop))
        {
            _keepHop = hop;
            _keepHopFor = next;
        }
        return false;
    }
}
