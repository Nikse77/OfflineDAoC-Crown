using System;
using System.Linq;
using System.Numerics;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.Scripts;

namespace DOL.GS
{
    /// <summary>
    /// Battleground tours (the fourth bot goal). A bot only ever goes to the battleground of its own level
    /// bracket, by the realm teleporters' [Battlegrounds] choice exactly as a player would, arriving at its
    /// realm's portal keep. Inside, enemies are found by the normal frontier threat scan; between fights the
    /// bot assaults the central keep when another realm holds it (guards, gates, then the lord through the
    /// normal capture pipeline) and otherwise roams around it with its squad; the keep's native guards hold
    /// it. Leaving uses the same exit players take, back to the realm's border keep.
    /// </summary>
    public sealed partial class AutonomousWorldBotController
    {
        // Teleporter trips into a battleground have no walking alternative.
        private const double BattlegroundNoWalkSeconds = 3600;
        private const int BattlegroundExitRadius = 400;
        // Owner 2026-11-27: the battleground teleporter is chosen once and kept for the whole trip. Re-picking the
        // nearest each tick made two almost equidistant Master Visurs pull bots back and forth (BG_PORTER_TRIP).
        private GameNPC _battlegroundPorter;
        private long _nextBattlegroundRoamTick;
        private Vector3? _battlegroundRoamPoint;

        private bool ExecuteBattleground(BotBrain brain, GameBot bot)
        {
            BattlegroundBrackets.Bracket bracket = BattlegroundBrackets.ForLevel(bot.Level);
            if (bracket == null)
            {
                // Out-levelled: the tour ends here; leaving the battleground happens on the next goal's travel.
                AutonomousObjectiveAssignments.EndBattlegroundTour(bot, $"Outgrew the battleground brackets at level {bot.Level}");
                _nextPlanTick = 0;
                return true;
            }
            if (bot.CurrentRegionID != bracket.RegionId)
            {
                GameLocation entry = BattlegroundBrackets.BotArrival(bracket, bot.Realm);
                return TravelToBattleground(bot, bracket, new(entry.X, entry.Y, entry.Z));
            }

            if (RestAtBattlegroundPortal(bot, bracket))
                return true;

            // Owner 2026-11-28: the hold status below returns before the brain's maintenance pass. While the party
            // musters, fetches or regroups, let each standing member cast its buffs here; otherwise the party waits
            // for buffs that never start and only the 300-second cap ends the hold.
            if (AutonomousBattlegroundSquads.HoldsForBuffs(bot) && brain != null &&
                brain.MaintainBattlegroundHoldBuffs())
                return true;

            // Owner 2026-11-27: the battleground party waits at its portal keep, opens a group of one, and collects a
            // waiting newcomer or released casualty with the whole party as in RvR. The frontier formation and
            // 600/300 helper below own the movement.
            if (TryBattlegroundPortalGroupLogic(brain, bot, bracket))
                return true;

            // Owner 2026-11-27: after a fight the leader holds the party around itself until the RvR-like readiness
            // (formation, resources, buffs, five-second settle) is met. The released at the keep do not hold it.
            if (AutonomousBattlegroundSquads.TryHoldForRegroup(bot, GameLoop.GameLoopTime))
            {
                bot.StopMovingOnPath();
                bot.StopMoving();
                if (!AutonomousGroupRecoveryState.ResourcesReady(bot.HealthPercent, bot.ManaPercent,
                        bot.EndurancePercent, bot.MaxMana > 0) && !BotRestRecovery.BlocksRest(bot))
                    bot.BeginRecoveryRest();
                SetBattlegroundStatus(bot, bracket, "Regrouping", "Waiting for the party, buffs and resources");
                return true;
            }

            // A battleground party's leader decides below; the others go where it goes, follow it with the same
            // 600/300 method and fight its fights. The head is always the squad leader.
            if (AutonomousBattlegroundSquads.LeaderOf(bot) is { } squadLeader && squadLeader != bot)
            {
                // Owner 2026-11-28: an eligible member keeps the ram before following the squad.
                if (TryBattlegroundSiegeJob(bot, bracket, allowAcquire: true))
                    return true;
                return TryBattlegroundGroupTravel(brain, bot, bracket);
            }
            AutonomousGroupFormationFollow.Release(bot);
            // A leader that already holds a siege job uses it before holding the squad.
            if (AutonomousSiegeJobs.Holds(bot) && TryBattlegroundSiegeJob(bot, bracket, allowAcquire: false))
                return true;
            if (TryBattlegroundGroupTravel(brain, bot, bracket))
                return true;

            AbstractGameKeep central = GameServer.KeepManager.GetKeepsOfRegion(bracket.RegionId)
                .FirstOrDefault(keep => !keep.IsPortalKeep); // starts neutral (realm none); taken from any realm
            // The keep is assaulted only while the realm's assault call lasts (AutonomousBattlegroundWave.AssaultCalled);
            // otherwise the bots hunt the other realms in the field.
            // Asked whoever holds the keep, so a call ends as soon as the realm takes it.
            bool called = central != null && AutonomousBattlegroundWave.AssaultCalled(bracket, bot.Realm, central);
            bool assault = called && central.Realm != bot.Realm;
            if (!assault) ResumeKeepTravel();
            if (central != null)
            {
                // Rebuilt only when the target changes (no per-turn allocation).
                if (_rvrDestination?.RegionId != bracket.RegionId || _rvrDestination.Id != $"rvr-keep-{central.KeepID}")
                {
                    _rvrApproachDestination = null;
                    _patrolDestination = null;
                    _rvrDestination = new($"rvr-keep-{central.KeepID}", central.Name, bracket.Name, bracket.RegionId,
                        central.X, central.Y, central.Z, 1, false, true);
                    ResumeKeepTravel();
                }
            }
            else
            {
                _rvrDestination = null;
            }
            _rvrSharedEvent = false;
            // Too few of the realm here for a wave: fight in the field instead of standing at the staging point or
            // feeding single bots to the keep's guards (Thidranki, 2026-10-17).
            bool tooFew = assault && AutonomousBattlegroundWave.TooFewForAssault(bot.Realm, bracket);
            _rvrIntent = assault && !tooFew ? AutonomousRvrEventLayer.Intent.AssaultKeep : AutonomousRvrEventLayer.Intent.Roam;
            if (tooFew)
                return RoamBattleground(bot, bracket, central);

            if (assault)
            {
                if (TryRunSiegeJob(bot)) return true;
                // The realm assaults as one wave (AutonomousBattlegroundWave); a bot in a fight finishes it first.
                if (!bot.InCombat && central != null &&
                    AutonomousBattlegroundWave.ShouldGather(bot, bracket, central, out Vector3 staging, out string gathered))
                {
                    if (Vector3.DistanceSquared(new(bot.X, bot.Y, bot.Z), staging) > 250 * 250)
                        IssuePath(bot, staging);
                    else
                    {
                        bot.StopMovingOnPath();
                        bot.StopMoving();
                    }
                    SetBattlegroundStatus(bot, bracket, "Gathering for the assault", $"{central.Name}: {gathered}");
                    return true;
                }
                GameLiving target = FindRvrTarget(bot) ?? FindReachableEnemyDoor(bot, central);
                if (target != null)
                {
                    AutonomousBattlegroundSquads.NoteCombat(bot.Group);
                    bot.StopMovingOnPath();
                    bot.StopMoving();
                    bot.TargetObject = target;
                    brain.AddToAggroList(target, Math.Max(100, target.EffectiveLevel * 12));
                    brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
                    SetBattlegroundStatus(bot, bracket, target is GameKeepDoor ? "Battering the keep gate" : "Assaulting the keep",
                        $"{central.Name} is held by {Holder(central)}", target.Name);
                    return false;
                }
                // Owner 2026-11-28: the long march to the keep is the frontier route
                // (FollowKeepTravel/RvrKeepRoute). The local BG steps below close the last
                // gate/lord stretch; once the bot is within BattlegroundLordReach of the lord
                // they take over at once. Waiting for the frontier route to return false kept
                // stormers retrying a stalled path 1,500-2,000 from the lord (RVR_KEEP_TRAVEL_STALL).
                GameKeepGuard lord = central.Guards.Values.FirstOrDefault(guard => guard is GuardLord && guard.IsAlive);
                bool lordStretch = lord != null && lord.CurrentRegionID == bot.CurrentRegionID &&
                    bot.IsWithinRadius(lord, BattlegroundLordReach);
                if (!lordStretch && FollowKeepTravel(bot, _rvrDestination))
                {
                    SetBattlegroundStatus(bot, bracket, $"Marching on {central.Name}", $"{Holder(central)} holds the central keep");
                    return true;
                }
                // At the keep the assault goes for the lord. Run 17 (2026-10-17): in all five battlegrounds the gates fell and
                // guards died for four hours while every lord stayed at 100% with no bot beside him; the assault walked to the
                // keep's centre and only took targets in reach there, and the lord stands upstairs. A closed gate on the way
                // is battered above (FindReachableEnemyDoor) as soon as the bot stands at it.
                if (lordStretch)
                {
                    // The frontier route ends here; the local gate/lord steps own the last stretch.
                    HandOverKeepTravel();
                    // The lord is a target only through FindRvrTarget, exactly as in the frontier:
                    // that method excludes him while any attackable door is closed and checks
                    // line of sight and the door-aware corridor. Here the assault only moves.
                    // In through a broken main gate, as players went: run 19 (2026-10-17) showed the stormers standing at a
                    // closed postern (never batterable) because the shortest path to the lord runs through it.
                    Vector3 here = new(bot.X, bot.Y, bot.Z);
                    if (_battlegroundGateKeep != central.KeepID || !bot.IsWithinRadius(lord, BattlegroundLordReach))
                    {
                        _battlegroundGateKeep = central.KeepID;
                        _battlegroundGatePassed = false;
                    }
                    // Already inside the walls: the broken outer gate is behind the bot. Do not send
                    // it back there; the lord path or the closed inner gate owns the rest.
                    if (CompanionKeepChase.IsInside(central, bot))
                        _battlegroundGatePassed = true;
                    GameKeepDoor gate = central.Doors.Values
                        .Where(door => door.IsAttackableDoor && !door.IsPostern && (!door.IsAlive || door.State == eDoorState.Open))
                        .OrderBy(door => bot.GetDistanceTo(door)).FirstOrDefault();
                    // Every main gate still shut: march on the nearest one and batter it (FindReachableEnemyDoor above
                    // takes it once in reach). Pathing to the lord through the closed keep found no path: 90 stormers of
                    // Dun Abermenai gave up their route that way in run 21 (2026-10-17).
                    if (gate == null && ClosedMainGate(bot, central) is { } shut)
                    {
                        // The door itself is a closed BlockingDoor polygon: walk to a proved spot
                        // just outside it, then the assault turn above batters it from there.
                        if (GameLoop.GameLoopTime >= _nextBattlegroundDoorApproachTick)
                        {
                            if (AutonomousBattlegroundDoors.TryDoorApproach(bot, central, shut, out Vector3 shutApproach) &&
                                IssuePath(bot, shutApproach, retargetWhileMoving: true))
                            {
                                _nextBattlegroundDoorApproachTick = GameLoop.GameLoopTime + 10_000;
                                TraceStorm(this, bot, central, lord, shut, "closed-gate-approach");
                                SetBattlegroundStatus(bot, bracket, "Marching on the keep gate", $"{central.Name}: the gates are shut", shut.Name);
                                return true;
                            }
                            _nextBattlegroundDoorApproachTick = GameLoop.GameLoopTime + 10_000;
                        }
                        // Each storm step turns the bot at once (a moving bot otherwise finished its previous walk first).
                        if (IssuePath(bot, new Vector3(shut.X, shut.Y, shut.Z), retargetWhileMoving: true))
                        {
                            TraceStorm(this, bot, central, lord, shut, "closed-gate");
                            SetBattlegroundStatus(bot, bracket, "Marching on the keep gate", $"{central.Name}: the gates are shut", shut.Name);
                            return true;
                        }
                    }
                    if (gate != null && !_battlegroundGatePassed)
                    {
                        if (bot.IsWithinRadius(gate, BattlegroundGateReached))
                            _battlegroundGatePassed = true;
                        else if (IssuePath(bot, new Vector3(gate.X, gate.Y, gate.Z), retargetWhileMoving: true))
                        {
                            TraceStorm(this, bot, central, lord, gate, "gate");
                            SetBattlegroundStatus(bot, bracket, "Storming the keep", $"{central.Name}: through the broken gate", lord.Name);
                            return true;
                        }
                        else TraceStorm(this, bot, central, lord, gate, "gate-path-refused");
                    }
                    if (IssuePath(bot, new Vector3(lord.X, lord.Y, lord.Z), retargetWhileMoving: true))
                    {
                        TraceStorm(this, bot, central, lord, gate, "lord");
                        SetBattlegroundStatus(bot, bracket, "Storming the keep", $"{central.Name}: heading for {lord.Name}", lord.Name);
                        return true;
                    }
                    TraceStorm(this, bot, central, lord, gate, "lord-path-refused");
                    // Owner 2026-11-28: the lord's route is refused by a closed enemy door. Go to a
                    // proved spot outside that door instead of standing short of it: the next assault
                    // turn finds the door in reach and batters it. The spot is validated with the same
                    // door-aware view, so this never becomes a route through the closed door.
                    if (ClosedMainGate(bot, central) is { } innerShut &&
                        GameLoop.GameLoopTime >= _nextBattlegroundDoorApproachTick)
                    {
                        if (AutonomousBattlegroundDoors.TryDoorApproach(bot, central, innerShut, out Vector3 doorApproach) &&
                            IssuePath(bot, doorApproach, retargetWhileMoving: true))
                        {
                            _nextBattlegroundDoorApproachTick = GameLoop.GameLoopTime + 10_000;
                            TraceStorm(this, bot, central, lord, innerShut, "closed-gate-approach");
                            SetBattlegroundStatus(bot, bracket, "Marching on the keep gate", $"{central.Name}: the gates are shut", innerShut.Name);
                            return true;
                        }
                        _nextBattlegroundDoorApproachTick = GameLoop.GameLoopTime + 10_000;
                    }
                }
                // With every main gate shut the keep's centre has no path (209 route give-ups in Abermenai, run 21): the
                // approach is then the nearest main gate.
                GameKeepDoor deadEndGate = !central.Doors.Values.Any(door =>
                        door.IsAttackableDoor && !door.IsPostern && (!door.IsAlive || door.State == eDoorState.Open))
                    ? ClosedMainGate(bot, central)
                    : null;
                Vector3 approach;
                if (_rvrApproachDestination is { } cachedApproach)
                    approach = cachedApproach;
                else if (deadEndGate != null)
                {
                    if (GameLoop.GameLoopTime >= _nextBattlegroundDoorApproachTick &&
                        AutonomousBattlegroundDoors.TryDoorApproach(bot, central, deadEndGate, out Vector3 gateApproach))
                    {
                        approach = gateApproach;
                        _nextBattlegroundDoorApproachTick = GameLoop.GameLoopTime + 10_000;
                    }
                    else
                    {
                        approach = new Vector3(deadEndGate.X, deadEndGate.Y, deadEndGate.Z);
                        _nextBattlegroundDoorApproachTick = GameLoop.GameLoopTime + 10_000;
                    }
                }
                else
                    approach = new Vector3(central.X, central.Y, central.Z);
                if (Vector3.DistanceSquared(new(bot.X, bot.Y, bot.Z), approach) > 120 * 120)
                    IssuePath(bot, approach);
                else
                {
                    bot.StopMovingOnPath();
                    bot.StopMoving();
                }
                SetBattlegroundStatus(bot, bracket, "At the keep assault approach", $"{central.Name} is held by {Holder(central)}");
                return true;
            }

            // Owner 2026-11-28: no bot is parked on the central keep's walls. The realm's bots roam and
            // fight with their squad leader; the keep's native guards hold it. Frontier defense posts are
            // unchanged (AutonomousWorldBotController.DefensivePost).
            return RoamBattleground(bot, bracket, central);
        }

        /// <summary>
        /// Owner 2026-11-27: the battleground party's portal-keep and regroup state. A non-stealth bot without a
        /// party goes to the portal; the formation pass joins it to a role-compatible party or opens a group of one.
        /// A party leaves when the same readiness as the frontier says so (members around the leader, RvR resources,
        /// buffs done); a waiting newcomer or released casualty is fetched by the whole party, as in RvR.
        /// Stealth classes (except the Minstrel) never enter this path.
        /// </summary>
        private bool TryBattlegroundPortalGroupLogic(BotBrain brain, GameBot bot, BattlegroundBrackets.Bracket bracket)
        {
            if (bot == null || bot.IsTemporaryGroupHelper || bot.IsPlayerLedGroup || !bot.IsAlive)
                return false;
            GameLocation arrival = BattlegroundBrackets.BotArrival(bracket, bot.Realm);
            if (arrival == null)
                return false;
            Vector2 portal = new(arrival.X, arrival.Y);
            // Owner 2026-11-27: stop at the arrival point when the leader fetches or musters. It is well inside the
            // frontier pickup radius, so a waiting member leaves the keep and joins the formation.
            bool atPortal = Vector2.DistanceSquared(new(bot.X, bot.Y), portal) <=
                (float)AutonomousBattlegroundSquads.PortalArrivalRadius * AutonomousBattlegroundSquads.PortalArrivalRadius;
            GameBot leader = AutonomousBattlegroundSquads.LeaderOf(bot);
            bool soloStealth = bot.CharacterClass != null &&
                AutonomousRvrFormation.IsSoloStealth((eCharacterClass)bot.CharacterClass.ID);

            // A newcomer without a party: go to the portal keep and wait. The formation pass joins it to a
            // role-compatible party or opens its own group of one; stealth classes stay solo and the Minstrel is a
            // normal party member.
            if (leader == null)
            {
                if (!AutonomousObjectiveAssignments.HasActivePveAssignment(bot.PersistentRecord, DateTime.UtcNow))
                {
                    AutonomousObjectiveAssignments.EndBattlegroundTour(bot, "Battleground tour ended");
                    return true;
                }
                if (soloStealth || bot.Group != null)
                    return false;
                // Owner 2026-11-27: finish the fight before walking to the portal; a grouped bot is handled below.
                if (bot.InCombat || bot.IsAttacking)
                    return false;
                if (!atPortal)
                {
                    if (IssuePath(bot, new Vector3(arrival.X, arrival.Y, arrival.Z)))
                    {
                        SetBattlegroundStatus(bot, bracket, "Heading to the portal keep", "Waiting there for a battleground party");
                        return true;
                    }
                    return false;
                }
                bot.StopMovingOnPath();
                bot.StopMoving();
                if (!bot.WaitingAtFrontierKeep)
                    bot.BeginBattlegroundWait("Waiting at the portal keep for a battleground party");
                SetBattlegroundStatus(bot, bracket, "Waiting for a party", "At the portal keep");
                return true;
            }

            bool mustering = AutonomousBattlegroundSquads.IsMustering(bot);
            bool fetching = AutonomousBattlegroundSquads.IsFetching(bot);
            // Owner 2026-11-27: a leader is not fetched by anyone. A newcomer wait ends as soon as it takes the
            // lead; a released leader keeps its wait until it is back at the portal keep and rested.
            if (leader == bot && bot.WaitingAtFrontierKeep)
            {
                if (!bot.BattlegroundWaitFromRelease)
                    bot.CompleteBattlegroundPickup("leader");
                else if (atPortal)
                    bot.CompleteBattlegroundPickup("leader-resumes");
            }
            bool needsFetch = leader == bot && AutonomousBattlegroundSquads.NeedsFetch(bot);
            bool anyWaiting = AutonomousBattlegroundSquads.AnyWaiting(bot.Group);
            if (!mustering && !fetching && !needsFetch && !anyWaiting)
                return false;

            if (leader == bot)
            {
                if (needsFetch)
                {
                    // Owner 2026-11-27: as in the frontier, the fetch is a step taken after the regroup. The party
                    // gathers, recovers and finishes its buffs around the leader first; then the whole party goes for
                    // the comrade waiting at the portal keep.
                    bool groupFighting = bot.Group.GetMembersInTheGroup().OfType<GameBot>()
                        .Any(member => member.InCombat || member.IsAttacking);
                    bool regroupFirst = !bot.WaitingAtFrontierKeep &&
                        AutonomousBattlegroundSquads.IsRegrouping(bot) &&
                        !AutonomousBattlegroundSquads.ReadyToStep(bot, GameLoop.GameLoopTime);
                    bool canStart = !bot.InCombat && !bot.IsAttacking && !groupFighting && !regroupFirst;
                    if (!canStart)
                    {
                        if (bot.WaitingAtFrontierKeep)
                        {
                            bot.StopMovingOnPath();
                            bot.StopMoving();
                            SetBattlegroundStatus(bot, bracket, "Waiting at the portal keep", "The party is coming for its members");
                            return true;
                        }
                        return false;
                    }
                    AutonomousBattlegroundSquads.BeginFetch(bot);
                    fetching = true;
                }

                if (mustering || fetching)
                {
                    if (!atPortal)
                    {
                        string goal = $"Battleground: {bracket.Name} (levels {bracket.MinLevel}-{bracket.MaxLevel})";
                        if (HoldForOwnGroup(bot, bracket.Name, "battleground-portal", eAutonomousObjectiveKind.Battleground, goal))
                            return true;
                        if (IssuePath(bot, new Vector3(arrival.X, arrival.Y, arrival.Z)))
                        {
                            SetBattlegroundStatus(bot, bracket,
                                fetching ? "Returning to the portal keep for the party" : "Leading the party to the portal keep",
                                fetching ? "A member waits at the portal" : "The party musters before it sets out");
                            return true;
                        }
                        return false;
                    }
                    bot.StopMovingOnPath();
                    bot.StopMoving();
                    if (fetching && AutonomousBattlegroundSquads.FetchReady(bot))
                    {
                        AutonomousBattlegroundSquads.CompleteFetch(bot);
                        SetBattlegroundStatus(bot, bracket, "Party reunited", "Setting out again");
                        return true;
                    }
                    if (mustering && AutonomousBattlegroundSquads.ReadyToStep(bot, GameLoop.GameLoopTime))
                    {
                        AutonomousBattlegroundSquads.Depart(bot);
                        SetBattlegroundStatus(bot, bracket, "Setting out", "The party leaves the portal keep together");
                        return true;
                    }
                    SetBattlegroundStatus(bot, bracket,
                        fetching ? "Party reunited at the portal keep" : "Mustering at the portal keep",
                        fetching ? "Waiting for every member" : "Waiting for the party, buffs and resources");
                    return true;
                }

                if (anyWaiting)
                {
                    bot.StopMovingOnPath();
                    bot.StopMoving();
                    SetBattlegroundStatus(bot, bracket, "Waiting at the portal keep", "The party is coming for its members");
                    return true;
                }
                return false;
            }

            // A member that waits at the portal keep does not walk away before its leader arrives.
            if (bot.WaitingAtFrontierKeep)
            {
                if (!atPortal)
                {
                    if (IssuePath(bot, new Vector3(arrival.X, arrival.Y, arrival.Z)))
                    {
                        SetBattlegroundStatus(bot, bracket, "Going to the portal keep", "Waiting there for the party");
                        return true;
                    }
                    return false;
                }
                if (!leader.IsAlive || !AutonomousRvrPickup.MemberJoinsLeader(bot.GetDistanceTo(leader)))
                {
                    bot.StopMovingOnPath();
                    bot.StopMoving();
                    SetBattlegroundStatus(bot, bracket, "Waiting at the portal keep", "The party is coming to fetch it");
                    return true;
                }
                bot.CompleteBattlegroundPickup("battleground-pickup");
            }

            // While the party musters or collects, every member stays with the leader and does not start an assault
            // alone. The ordinary formation follow below owns the movement.
            if (mustering || fetching || anyWaiting)
                return FollowBattlegroundSquad(brain, bot, bracket, leader);
            return false;
        }

        public const int BattlegroundPortalRestRadius = 1_000;
        private bool _battlegroundPortalResting;

        /// <summary>
        /// Owner 2026-10-27: a bot at its realm's portal keep (released there, or just arrived) recovers before it
        /// goes back out; it woke with a third of its health and ran straight back into the fight.
        /// Owner 2026-11-27: the same RvR resources (90% health, 80% power, 80% endurance) end the rest, not full bars.
        /// An enemy close enough to block resting sends it out as before.
        /// </summary>
        private bool RestAtBattlegroundPortal(GameBot bot, BattlegroundBrackets.Bracket bracket)
        {
            GameLocation arrival = BattlegroundBrackets.BotArrival(bracket, bot.Realm);
            bool atPortal = arrival != null && Vector2.DistanceSquared(new(bot.X, bot.Y), new(arrival.X, arrival.Y)) <=
                (float)BattlegroundPortalRestRadius * BattlegroundPortalRestRadius;
            bool ready = AutonomousGroupRecoveryState.ResourcesReady(bot.HealthPercent, bot.ManaPercent,
                bot.EndurancePercent, bot.MaxMana > 0);
            // Owner 2026-10-27: during the realm's assault call a released bot goes straight back to the assault.
            // Owner 2026-11-27: a party at the portal rests even then; its departure and fetch wait for the RvR resources.
            bool calling = AutonomousBattlegroundSquads.SkipsPortalRestDuringAssault(
                AutonomousBattlegroundWave.IsCalled(bracket.RegionId, bot.Realm),
                bot.WaitingAtFrontierKeep || AutonomousBattlegroundSquads.LeaderOf(bot) != null);
            if (!atPortal || ready || calling || BotRestRecovery.BlocksRest(bot))
            {
                if (_battlegroundPortalResting)
                {
                    _battlegroundPortalResting = false;
                    bot.WakeRecoveryRest();
                }
                return false;
            }
            _battlegroundPortalResting = true;
            bot.StopMovingOnPath();
            bot.StopMoving();
            bot.BeginRecoveryRest();
            SetBattlegroundStatus(bot, bracket, "Recovering at the portal keep",
                $"HP {bot.HealthPercent}% • power {bot.ManaPercent}% • endurance {bot.EndurancePercent}%");
            return true;
        }

        /// <summary>Owner 2026-11-25: every battleground squad move uses the same 600/300 method. The head is the squad
        /// leader; the leader holds for its members and the members follow it.</summary>
        private bool TryBattlegroundGroupTravel(BotBrain brain, GameBot bot, BattlegroundBrackets.Bracket bracket)
        {
            GameBot leader = AutonomousBattlegroundSquads.LeaderOf(bot);
            if (leader == null || bot.Group == null)
                return false;
            if (leader != bot)
                return FollowBattlegroundSquad(brain, bot, bracket, leader);
            string goal = $"Battleground: {bracket.Name} (levels {bracket.MinLevel}-{bracket.MaxLevel})";
            return HoldForOwnGroup(bot, bracket.Name, bracket.Name, eAutonomousObjectiveKind.Battleground, goal);
        }

        /// <summary>
        /// Owner 2026-11-28: the squad leader was the only one who reached TryRunSiegeJob; with a
        /// healer or caster leader nobody operated the ram. An eligible member now keeps an existing
        /// job, or takes a free one beside the assaulted keep, before following.
        /// </summary>
        private bool TryBattlegroundSiegeJob(GameBot bot, BattlegroundBrackets.Bracket bracket, bool allowAcquire)
        {
            if (!AutonomousSiegeJobs.Eligible(bot))
                return false;
            AbstractGameKeep central = GameServer.KeepManager.GetKeepsOfRegion(bracket.RegionId)
                .FirstOrDefault(keep => !keep.IsPortalKeep);
            if (central == null)
                return false;
            bool assault = central.Realm != bot.Realm &&
                AutonomousBattlegroundWave.AssaultCalled(bracket, bot.Realm, central);
            bool tooFew = AutonomousBattlegroundWave.TooFewForAssault(bot.Realm, bracket);
            bool holdsJob = AutonomousSiegeJobs.Holds(bot);
            bool nearKeep = bot.GetDistanceTo(new Point3D(central.X, central.Y, central.Z)) <= 3000;
            if (!AutonomousSiegeJobs.SquadMemberMayOperate(true, assault, tooFew, holdsJob, nearKeep, allowAcquire))
                return false;
            // A new engine is only taken when the wave goes in; an existing job continues.
            if (!holdsJob && AutonomousBattlegroundWave.ShouldGather(bot, bracket, central, out _, out _))
                return false;
            if (_rvrDestination?.RegionId != bracket.RegionId || _rvrDestination.Id != $"rvr-keep-{central.KeepID}")
            {
                _rvrApproachDestination = null;
                _patrolDestination = null;
                _rvrDestination = new($"rvr-keep-{central.KeepID}", central.Name, bracket.Name, bracket.RegionId,
                    central.X, central.Y, central.Z, 1, false, true);
                ResumeKeepTravel();
            }
            _rvrSharedEvent = false;
            _rvrIntent = AutonomousRvrEventLayer.Intent.AssaultKeep;
            return TryRunSiegeJob(bot);
        }

        /// <summary>
        /// A battleground party member: it joins any fight of the party in assist range, walks to a member fighting
        /// further away, and otherwise keeps its formation slot around the leader (AutonomousGroupFormationFollow).
        /// </summary>
        private bool FollowBattlegroundSquad(BotBrain brain, GameBot bot, BattlegroundBrackets.Bracket bracket, GameBot leader)
        {
            // Owner 2026-11-28: the battleground uses the frontier's combat path, not the
            // PvE assist. A fighting member yields to the brain's own target (and to the
            // frontier-style group help) exactly as a frontier party does.
            if (bot.InCombat || brain.HasAggro || bot.IsAttacking)
            {
                AutonomousBattlegroundSquads.NoteCombat(bot.Group);
                AutonomousGroupFormationFollow.Release(bot);
                return false;
            }
            if (brain.CheckHeals()) return true;
            // The frontier party's help: the nearest fighting member's enemy is taken when it is
            // in assist range, otherwise the member walks to the fighter first. The same method,
            // so the battleground no longer has a PvE target assist of its own.
            if (TryHelpGroupFighter(bot, bracket.Name, $"battleground-{bracket.RegionId}",
                    eAutonomousObjectiveKind.Battleground, null))
            {
                AutonomousBattlegroundSquads.NoteCombat(bot.Group);
                AutonomousGroupFormationFollow.Release(bot);
                return true;
            }
            if (!leader.IsAlive || leader.CurrentRegionID != bot.CurrentRegionID)
            {
                // The coordinator pass picks a living leader within ten seconds; hold until then.
                AutonomousGroupFormationFollow.Release(bot);
                bot.StopMovingOnPath();
                bot.StopMoving();
                SetBattlegroundStatus(bot, bracket, "Waiting for the party leader", $"{leader.Name} is down");
                return true;
            }
            // Owner 2026-11-27: a member stalled for minutes is brought to its leader as in a frontier party; otherwise
            // it could block the regroup (and so the next step or the fetch) forever.
            if (AutonomousGroupMemberStall.TryRecoverToLeader(bot, leader))
            {
                ResetRouteOrderState();
                return true;
            }
            if (AutonomousBattlegroundSquads.IsRegrouping(bot) &&
                AutonomousRendezvousAttendance.FollowsLeader(leader, bot, true) &&
                !AutonomousGroupRecoveryState.ResourcesReady(bot.HealthPercent, bot.ManaPercent,
                    bot.EndurancePercent, bot.MaxMana > 0) && !BotRestRecovery.BlocksRest(bot))
            {
                bot.BeginRecoveryRest();
                SetBattlegroundStatus(bot, bracket, "Recovering after the fight",
                    $"{leader.Name}'s party is regrouping");
                return true;
            }
            // Owner 2026-11-27: the same formation, catch-up and repath method as a frontier party. The members never
            // plan their own roads; they hold the shared formation slot and only replan when they fall behind it.
            Vector3 center = leader.IsMoving
                ? AutonomousGroupMotion.PredictLeader(leader)
                : new Vector3(leader.X, leader.Y, leader.Z);
            Vector3 slot = AutonomousBotGroupCoordinator.FormationPoint(bot, center, false);
            AutonomousGroupMarchRoster.MarkMarching(bot, GameLoop.GameLoopTime);
            // Owner 2026-12-05: a member behind its slot runs a flat 20% faster (AutonomousGroupPace).
            if (bot.CurrentRegionID == leader.CurrentRegionID)
                AutonomousGroupPace.BeginMemberChase(bot, leader, slot - center);
            else
                AutonomousGroupPace.EndMemberChase(bot);
            if (Vector3.DistanceSquared(new(bot.X, bot.Y, bot.Z), slot) < FormationFollowReach * FormationFollowReach)
            {
                AutonomousGroupFormationFollow.Ensure(bot, leader, center, slot, false);
                AutonomousGroupPace.ConfirmMemberChase(bot, true);
            }
            else if (AutonomousMarchRepath.ShouldReplan(bot.IsMoving, GameLoop.GameLoopTime, _nextFollowRepath))
            {
                _nextFollowRepath = GameLoop.GameLoopTime + AutonomousMarchRepath.NextDelayMilliseconds(bot.ObjectID);
                AutonomousGroupFormationFollow.Release(bot);
                IssuePath(bot, slot, retargetWhileMoving: true);
                AutonomousGroupPace.ConfirmMemberChase(bot, true);
            }
            AutonomousGroupPace.ConfirmMemberChase(bot, false);
            SetBattlegroundStatus(bot, bracket, $"With {leader.Name}'s party", leader.PersistentRecord?.ObjectivePhase ?? "Roaming the battleground");
            return true;
        }

        private bool RoamBattleground(GameBot bot, BattlegroundBrackets.Bracket bracket, AbstractGameKeep central)
        {
            long now = GameLoop.GameLoopTime;
            Vector3 current = new(bot.X, bot.Y, bot.Z);
            if (!_battlegroundRoamPoint.HasValue || now >= _nextBattlegroundRoamTick ||
                Vector3.DistanceSquared(current, _battlegroundRoamPoint.Value) < 200 * 200)
            {
                Vector3 anchor = ChooseRoamPoint(bot, bracket, central, current, out bool hunting);
                _battlegroundRoamPoint = anchor;
                // A hunt follows moving prey, so its point is refreshed sooner.
                _nextBattlegroundRoamTick = now + (hunting ? 45_000 : 120_000) + bot.ObjectID % 15_000;
                _battlegroundHunting = hunting;
            }
            IssueVariedRvrPath(bot, _battlegroundRoamPoint.Value);
            SetBattlegroundStatus(bot, bracket, _battlegroundHunting ? "Hunting enemy realms" : "Roaming the battleground",
                central == null ? "Hunting enemy realms on the field" : $"{central.Name} is held by {Holder(central)}");
            return true;
        }

        /// <summary>
        /// Picks the next roam point. A visible enemy is still hunted first. Otherwise the bot takes
        /// the next point of its zone's precomputed catalog, so the whole map is covered and no
        /// pathfinding runs in the AI turn. The old reachable-random-point fallback is kept only
        /// while the background build of a zone is not ready yet.
        /// </summary>
        private Vector3 ChooseRoamPoint(GameBot bot, BattlegroundBrackets.Bracket bracket, AbstractGameKeep central,
            Vector3 current, out bool hunting)
        {
            Vector3? prey = HuntPoint(bot, bracket, central);
            if (prey.HasValue)
            {
                hunting = true;
                return prey.Value;
            }
            hunting = false;

            Zone zone = bot.CurrentZone;
            ushort zoneId = zone?.ID ?? 0;
            Vector3[] catalog = AutonomousBattlegroundPatrolPoints.PointsOf(bot.CurrentRegionID, zoneId);
            if (catalog.Length > 0)
            {
                int next = _battlegroundPatrolCursor < 0
                    ? Random.Shared.Next(catalog.Length)
                    : (_battlegroundPatrolCursor + 1) % catalog.Length;
                // Do not spend a turn on the point we are already standing on.
                for (int skip = 0; skip < catalog.Length &&
                     Vector3.DistanceSquared(current, catalog[next]) < 500 * 500; skip++)
                    next = (next + 1) % catalog.Length;
                _battlegroundPatrolCursor = next;
                return catalog[next];
            }
            AutonomousBattlegroundPatrolPoints.EnsureBuild(bot.CurrentRegionID, zoneId);

            IPathfindingMgr nav = PathfindingProvider.Instance;
            bool canCheck = zone != null && nav.IsAvailable && nav.HasNavmesh(zone);
            for (int attempt = 0; attempt < 5; attempt++)
            {
                Vector3 anchor = PatrolPoint(bot, bracket, central, current);
                if (!canCheck)
                    return anchor;

                // Landmark heights come from stored coordinates; settle them on the mesh first.
                anchor = nav.GetClosestPoint(zone, anchor, 700, 700, 6000, nav.DefaultFilters) ?? anchor;
                if (!HasRoute(nav, zone, current, anchor))
                    continue;

                // The random offset is only kept when it, too, has a complete route.
                Vector3? random = nav.GetRandomPoint(zone, anchor, 900, nav.DefaultFilters);
                if (random.HasValue && HasRoute(nav, zone, current, random.Value))
                    anchor = random.Value;
                return anchor;
            }

            // No reachable field point this time: go to the central keep rather than the border.
            if (central != null && canCheck)
            {
                Vector3 keep = new(central.X, central.Y, central.Z);
                Vector3? floor = nav.GetClosestPoint(zone, keep, 700, 700, 6000, nav.DefaultFilters);
                if (floor.HasValue && HasRoute(nav, zone, current, floor.Value))
                    return floor.Value;
            }
            return current;
        }

        private static bool HasRoute(IPathfindingMgr nav, Zone zone, Vector3 from, Vector3 to) =>
            AutonomousZoneItinerary.HasCompleteCorridor(nav, zone, from, to) &&
            AutonomousZoneItinerary.HasCompleteCorridor(nav, zone, to, from);

        // Owner 2026-11-28: with no assault call the groups were still massing at the central keep.
        // The field starts 6,000 out, and an enemy-held keep is not hunted inside that ring; the
        // holders may still defend their own keep.
        public const int BattlegroundHuntKeepDistance = 6_000;
        public const int BattlegroundHuntPortalDistance = 3_000;
        // Owner 2026-10-27: hunting the nearest enemies anywhere drew all three realms into one crowd by the central
        // keep's moat. A bot only hunts what it can see, and otherwise patrols a point of its own in the field.
        public const int BattlegroundHuntSightRange = 4_000;
        // Owner 2026-10-30: a bot sees 4,000 units ahead in a 180 degree arc (the way it faces, which is its way of
        // march while it walks) and only 1,200 units in the rest of the circle.
        public const double BattlegroundHuntSightArc = 180;
        public const int BattlegroundHuntSideSightRange = 1_200;

        /// <summary>
        /// Whether a bot sees something <paramref name="distance"/> units away at <paramref name="angleDegrees"/> from the
        /// way it faces (0 = straight ahead, growing clockwise to 360): far inside the arc ahead, near everywhere else.
        /// </summary>
        public static bool BattlegroundSees(float distance, float angleDegrees)
        {
            if (distance <= BattlegroundHuntSideSightRange)
                return true;
            float half = (float)BattlegroundHuntSightArc / 2;
            return distance <= BattlegroundHuntSightRange && (angleDegrees < half || angleDegrees >= 360 - half);
        }
        public const int BattlegroundPatrolMaximumDistance = 14_000;
        /// <summary>Keep a patrol point this far from the zone border: Cathal's central keep is only about 4,000 from the east edge.</summary>
        public const int BattlegroundPatrolBorderMargin = 1_000;
        private bool _battlegroundHunting;
        private int _battlegroundPatrolCursor = -1;

        /// <summary>
        /// A patrol point of the bot's own: a random direction from the central keep, between
        /// <see cref="BattlegroundHuntKeepDistance"/> and <see cref="BattlegroundPatrolMaximumDistance"/> from it, kept
        /// away from the enemy portal keeps. Each party draws its own, so the parties spread over the field and meet
        /// where their patrols cross.
        /// </summary>
        private static Vector3 PatrolPoint(GameBot bot, BattlegroundBrackets.Bracket bracket, AbstractGameKeep central, Vector3 current)
        {
            if (central == null) return current;
            Vector2[] enemyPortals = EnemyPortals(bot, bracket);
            Vector3 keep = new(central.X, central.Y, central.Z);
            for (int attempt = 0; attempt < 8; attempt++)
            {
                double angle = Random.Shared.NextDouble() * Math.PI * 2;
                float distance = BattlegroundHuntKeepDistance +
                    (float)Random.Shared.NextDouble() * (BattlegroundPatrolMaximumDistance - BattlegroundHuntKeepDistance);
                Vector3 point = keep + new Vector3((float)Math.Cos(angle) * distance, (float)Math.Sin(angle) * distance, 0);
                Zone zone = bot.CurrentRegion?.GetZone((int)point.X, (int)point.Y);
                if (zone == null)
                    continue;
                if (point.X < zone.XOffset + BattlegroundPatrolBorderMargin ||
                    point.X > zone.XOffset + zone.Width - BattlegroundPatrolBorderMargin ||
                    point.Y < zone.YOffset + BattlegroundPatrolBorderMargin ||
                    point.Y > zone.YOffset + zone.Height - BattlegroundPatrolBorderMargin)
                    continue;
                if (enemyPortals.All(portal => Vector2.DistanceSquared(new(point.X, point.Y), portal) >
                        (float)BattlegroundHuntPortalDistance * BattlegroundHuntPortalDistance))
                    return point;
            }
            // No usable point this time: stay put, and the roam picks again on the next turn.
            return current;
        }

        private static Vector2[] EnemyPortals(GameBot bot, BattlegroundBrackets.Bracket bracket) =>
            new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia }
                .Where(realm => realm != bot.Realm)
                .Select(realm => BattlegroundBrackets.BotArrival(bracket, realm))
                .Where(arrival => arrival != null)
                .Select(arrival => new Vector2(arrival.X, arrival.Y))
                .ToArray();

        /// <summary>
        /// Where to hunt: one of the nearest enemy-realm bots or players within sight
        /// (<see cref="BattlegroundHuntSightRange"/> in the 180 degree arc ahead, <see cref="BattlegroundHuntSideSightRange"/>
        /// elsewhere), alive, not inside a keep that is not ours and not by an enemy
        /// portal keep (its guards). Parties meet parties because the leader picks the prey and the others follow.
        /// </summary>
        private static Vector3? HuntPoint(GameBot bot, BattlegroundBrackets.Bracket bracket, AbstractGameKeep central)
        {
            Vector2[] enemyPortals = EnemyPortals(bot, bracket);
            bool foreignKeep = central != null && central.Realm != bot.Realm;
            bool Huntable(GameLiving enemy) =>
                enemy != null && enemy.IsAlive && enemy.CurrentRegionID == bracket.RegionId && enemy.Realm != bot.Realm &&
                AutonomousFairplay.MayAttack(bot, enemy) &&
                // a hidden enemy by the sight of BotRvrAmbush.SeesHidden, a visible one by the arc above (owner 2026-11-25)
                (enemy.IsStealthed
                    ? BotRvrAmbush.SeesHidden(bot, enemy, bot.GetDistanceTo(enemy), bot.GetAngle(enemy))
                    : BattlegroundSees(bot.GetDistanceTo(enemy), bot.GetAngle(enemy))) &&
                enemy.Realm is eRealm.Albion or eRealm.Midgard or eRealm.Hibernia &&
                !(foreignKeep && CompanionKeepChase.IsInside(central, enemy)) &&
                (!foreignKeep ||
                 Vector2.DistanceSquared(new(enemy.X, enemy.Y), new(central.X, central.Y)) >
                 (float)BattlegroundHuntKeepDistance * BattlegroundHuntKeepDistance) &&
                enemyPortals.All(portal => Vector2.DistanceSquared(new(enemy.X, enemy.Y), portal) >
                    (float)BattlegroundHuntPortalDistance * BattlegroundHuntPortalDistance);
            GameLiving[] prey = AutonomousBotRegistry.Snapshot().Cast<GameLiving>()
                .Concat(ClientService.Instance.GetPlayersOfRegion(bot.CurrentRegion))
                .Where(Huntable)
                .OrderBy(enemy => bot.GetDistanceTo(enemy))
                .Take(5)
                .ToArray();
            if (prey.Length == 0) return null;
            GameLiving pick = prey[Random.Shared.Next(prey.Length)];
            return new Vector3(pick.X, pick.Y, pick.Z);
        }

        // Stormers stop 1,600-2,500 from the lord with the gates down (runs 18-21), though the mesh reaches him from the
        // gates (navmesh probe 2026-10-17). One line every 20 s server-wide says where a stormer stands and what it walks to.
        private static long _nextStormTraceTick;
        private static void TraceStorm(AutonomousWorldBotController controller, GameBot bot, AbstractGameKeep keep, GameKeepGuard lord,
            GameKeepDoor gate, string step)
        {
            long now = GameLoop.GameLoopTime;
            long next = System.Threading.Interlocked.Read(ref _nextStormTraceTick);
            if (now < next || System.Threading.Interlocked.CompareExchange(ref _nextStormTraceTick, now + 20_000, next) != next)
                return;
            var mover = bot.movementComponent;
            Log.Info($"BG_STORM_TRACE bot={bot.Name} keep=\"{keep.Name}\" step={step} at={bot.X},{bot.Y},{bot.Z} " +
                     $"toLord={(int)bot.GetDistanceTo(lord)} lordAt={lord.X},{lord.Y},{lord.Z} " +
                     $"gate={(gate == null ? "none" : $"{gate.DoorId}@{gate.X},{gate.Y},{gate.Z} alive={gate.IsAlive} state={gate.State} toGate={(int)bot.GetDistanceTo(gate)}")} " +
                     $"moving={bot.IsMoving} path={mover?.LastPathfindingStatus} dest={(mover == null ? "-" : $"{mover.Destination.X:0},{mover.Destination.Y:0},{mover.Destination.Z:0}")} " +
                     $"inCombat={bot.InCombat} target={bot.TargetObject?.Name} " +
                     // Why a stormer stands between turns (run 22: 55% of the samples at the gate step stood 3,300 from it).
                     $"issued={Format(controller._issuedRouteDestination)} recovery={Format(controller._routeRecoveryWaypoint)} " +
                     $"orderIn={Math.Max(0, controller._nextMoveOrderTick - now)} stallReplans={controller._routeStallReplans} " +
                     // 2026-10-27: stormers inside Dun Murdaigean's broken gate stood still with the lord's path "found" though
                     // the mesh walks there (navmesh probe); the mover's own route says where it ends.
                     // 2026-10-28: 14 Albion stormers stood in a pocket at Caer Caledon; the same query on the installed mesh gives
                     // full routes (50, 31 and 87 nodes), so the raw answer of the live mesh, doors included, is compared here.
                     $"raw=\"{RawPathProbe(bot, controller._issuedRouteDestination ?? (gate == null ? new Vector3(lord.X, lord.Y, lord.Z) : new Vector3(gate.X, gate.Y, gate.Z)))}\" " +
                     $"route=\"{(mover is NpcMovementComponent npcMover ? npcMover.DescribeRouteState() : "-")}\"");

            static string Format(Vector3? point) => point is { } p ? $"{p.X:0},{p.Y:0},{p.Z:0}" : "-";
        }

        /// <summary>The live navmesh's own answer from where the bot stands: status, node count and how far the last node is from
        /// the target, with the default filters and with the door-avoiding ones (diagnostics only).</summary>
        private static string RawPathProbe(GameBot bot, Vector3 target)
        {
            Zone zone = bot.CurrentZone;
            if (zone == null || !PathfindingProvider.Instance.IsAvailable) return "-";
            Vector3 start = new(bot.X, bot.Y, bot.Z);
            Span<WrappedPathfindingNode> nodes = stackalloc WrappedPathfindingNode[256];
            return $"default={ProbeFilters(zone, start, target, PathfindingProvider.Instance.DefaultFilters, nodes)} " +
                   $"avoidDoors={ProbeFilters(zone, start, target, PathfindingProvider.Instance.BlockingDoorAvoidanceFilters, nodes)}";
        }

        private static string ProbeFilters(Zone zone, Vector3 start, Vector3 target, EDtPolyFlags[] filters,
            Span<WrappedPathfindingNode> nodes)
        {
            PathfindingResult result = PathfindingProvider.Instance.GetPathStraight(zone, start, target, filters, nodes);
            int count = Math.Min(result.NodeCount, nodes.Length);
            return $"{result.Status}:{result.NodeCount}:end={(count > 0 ? (int)Vector3.Distance(nodes[count - 1].Position, target) : -1)}";
        }

        public const int BattlegroundLordReach = 4_000;
        public const int BattlegroundGateReached = 250;
        private int _battlegroundGateKeep;
        private bool _battlegroundGatePassed;
        // Owner 2026-11-28: a failed search for a spot outside a closed gate waits before trying again;
        // the corridor search is expensive and the door does not move.
        private long _nextBattlegroundDoorApproachTick;
        public const int BattlegroundLordStrike = 900;

        private static string Holder(AbstractGameKeep keep) =>
            keep.Realm == eRealm.None ? "its neutral guards" : GlobalConstants.RealmToName(keep.Realm);

        /// <summary>The nearest standing, closed main gate (not a postern) of the keep.</summary>
        private static GameKeepDoor ClosedMainGate(GameBot bot, AbstractGameKeep keep) =>
            keep?.Doors.Values
                .Where(door => door.IsAlive && door.IsAttackableDoor && !door.IsPostern && door.State == eDoorState.Closed)
                .OrderBy(bot.GetDistanceTo)
                .FirstOrDefault();

        /// <summary>A closed gate of the enemy-held keep that this bot can stand at and hit, like players did.</summary>
        private static GameKeepDoor FindReachableEnemyDoor(GameBot bot, AbstractGameKeep keep)
        {
            if (keep == null || keep.Realm == bot.Realm) return null;
            return keep.Doors.Values
                .Where(door => door.IsAlive && door.IsAttackableDoor && door.State == eDoorState.Closed &&
                               bot.IsWithinRadius(door, 450) && GameServer.ServerRules.IsAllowedToAttack(bot, door, true))
                .OrderBy(bot.GetDistanceTo)
                .FirstOrDefault();
        }

        /// <summary>Teleporter trip into the bracket's battleground (walking to a realm teleporter first when needed).</summary>
        private bool TravelToBattleground(GameBot bot, BattlegroundBrackets.Bracket bracket, Vector3 goal)
        {
            if (BattlegroundBrackets.IsBattlegroundRegion(bot.CurrentRegionID))
            {
                _battlegroundPorter = null;
                return LeaveBattleground(bot);
            }
            if (!BattlegroundBrackets.Allows(bracket, bot.Level)) return false;
            if (TryTownTeleport(bot, bracket.RegionId, goal, BattlegroundNoWalkSeconds)) return true;

            GameNPC porter = NearestRealmTeleporter(bot, _battlegroundPorter);
            _battlegroundPorter = porter;
            if (porter == null)
            {
                AutonomousObjectiveAssignments.EndBattlegroundTour(bot, AutonomousObjectiveAssignments.NoRealmTeleporterReason);
                return true;
            }
            SetStatus(bot, $"Heading to {porter.Name}", $"Battleground: {bracket.Name}",
                $"Walking to the teleporter for {bracket.Name}", porter.Name, porter.CurrentZone?.Description ?? string.Empty);
            TracePorterTrip(bot, porter);
            if (bot.CurrentRegionID == porter.CurrentRegionID)
                return IssuePath(bot, AutonomousTownTeleporters.StandOff(porter, bot));
            CampDestination previous = _camp;
            _camp = new("battleground-teleporter", porter.Name, porter.CurrentZone?.Description ?? string.Empty,
                porter.CurrentRegionID, porter.X, porter.Y, porter.Z, 1, false, false);
            try { return TravelAcrossRegions(bot); }
            finally { _camp = previous; }
        }

        private long _porterTripSinceTick, _porterTripLastTick, _nextPorterTripTraceTick;

        // 2026-10-28: eight battleground-tour bots (two at the very same spot) were still "Heading to" their realm teleporter
        // 45 minutes after the start, 52,000-92,000 units from the crossing to the capital (a 4-8 minute walk), with no route
        // stall or recovery logged. After ten minutes on the way, say where the bot stands, every five.
        private void TracePorterTrip(GameBot bot, GameNPC porter)
        {
            long now = GameLoop.GameLoopTime;
            if (_porterTripSinceTick == 0 || now - _porterTripLastTick > 60_000)
                _porterTripSinceTick = now;
            _porterTripLastTick = now;
            if (now - _porterTripSinceTick < 600_000 || now < _nextPorterTripTraceTick) return;
            _nextPorterTripTraceTick = now + 300_000;
            DbZonePoint crossing = bot.CurrentRegionID == porter.CurrentRegionID
                ? null : FindNextCrossing(bot, porter.CurrentRegionID, porter.X, porter.Y);
            string mover = bot.movementComponent is NpcMovementComponent npcMover ? npcMover.DescribeRouteState() : "-";
            Log.Warn($"BG_PORTER_TRIP bot={bot.Name} id={bot.DatabaseID} level={bot.Level} realm={GlobalConstants.RealmToName(bot.Realm)} " +
                     $"porter=\"{porter.Name}\" porterRegion={porter.CurrentRegionID} region={bot.CurrentRegionID} " +
                     $"position={bot.X},{bot.Y},{bot.Z} tripSeconds={(now - _porterTripSinceTick) / 1000} " +
                     $"toPorter={(bot.CurrentRegionID == porter.CurrentRegionID ? (int)bot.GetDistanceTo(porter) : -1)} " +
                     $"crossing={(crossing == null ? "-" : $"{crossing.SourceX},{crossing.SourceY} toCrossing={Distance(bot.X, bot.Y, crossing.SourceX, crossing.SourceY)}")} " +
                     $"moving={bot.IsMoving} issued={(_issuedRouteDestination is { } d ? $"{d.X:0},{d.Y:0},{d.Z:0}" : "-")} " +
                     $"orderIn={Math.Max(0, _nextMoveOrderTick - now)} stallReplans={_routeStallReplans} activity=\"{bot.PersistentRecord?.Activity}\" {mover}");
        }

        /// <summary>The bot's own-realm teleporter: one in this region first, otherwise one in the realm's capital.
        /// The porter already chosen for this trip is kept while it is usable.</summary>
        private static GameNPC NearestRealmTeleporter(GameBot bot, GameNPC current)
        {
            GameNPC local = AutonomousTownTeleporters.Porters(bot.CurrentRegion)
                .Where(porter => porter.Realm == bot.Realm)
                .OrderBy(porter => Vector2.DistanceSquared(new(bot.X, bot.Y), new(porter.X, porter.Y)))
                .FirstOrDefault();
            if (local != null)
            {
                bool currentUsable = AutonomousTownTeleporters.IsBotTeleporter(current) &&
                                     current.ObjectState == GameObject.eObjectState.Active &&
                                     current.Realm == bot.Realm && current.CurrentRegionID == bot.CurrentRegionID;
                return ChooseTeleporter(current, local, currentUsable);
            }
            ushort capital = bot.Realm switch { eRealm.Albion => 10, eRealm.Midgard => 101, eRealm.Hibernia => 201, _ => (ushort)0 };
            return capital == 0 ? null : AutonomousTownTeleporters.Porters(WorldMgr.GetRegion(capital))
                .FirstOrDefault(porter => porter.Realm == bot.Realm);
        }

        /// <summary>Owner 2026-11-27: a usable teleporter already chosen for the trip is kept for the whole trip; only
        /// an unusable choice (gone, other realm or other region) is replaced by the nearest.</summary>
        public static GameNPC ChooseTeleporter(GameNPC chosen, GameNPC nearest, bool chosenUsable) =>
            chosenUsable ? chosen : nearest;

        /// <summary>
        /// The players' way out. The classic battlegrounds walk back to the realm's arrival point and take the
        /// client exit; Cathal Valley has no client exit, so its bots use the same destination as the clickable
        /// portal directly. Both go to the realm's border keep (the destinations KeepManager.ExitBattleground
        /// uses).
        /// </summary>
        private bool LeaveBattleground(GameBot bot)
        {
            BattlegroundBrackets.Bracket here = BattlegroundBrackets.ForRegion(bot.CurrentRegionID);
            if (here == null) return false;

            GameLocation portalExit = BattlegroundBrackets.ExitDestination(here, bot.Realm);
            if (portalExit != null)
            {
                // Cathal's portal is clickable only for players; a bot takes the same destination directly.
                if (bot.InCombat) return false;
                bot.StopMovingOnPath();
                bot.StopMoving();
                if (!bot.MoveTo(portalExit.RegionID, portalExit.X, portalExit.Y, portalExit.Z, portalExit.Heading))
                    return false;
                Log.Info($"AUTONOMOUS_BATTLEGROUND_EXIT bot={bot.Name} id={bot.DatabaseID} realm={GlobalConstants.RealmToName(bot.Realm)} level={bot.Level} " +
                         $"battleground={here.Name} destination=\"Cathal Valley exit portal\"");
                bot.ForcePathReplot();
                AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Movement);
                AutonomousBotStatusPersistence.Queue(bot, true);
                ResetRouteOrderState();
                _nextPlanTick = 0;
                return true;
            }

            DbTeleport exit = BattlegroundExit(bot.Realm);
            if (exit == null) return false;
            GameLocation entry = BattlegroundBrackets.BotArrival(here, bot.Realm);
            // Walk to the mesh floor at the realm's arrival point (the exit portal is there).
            Vector3 exitSpot = AutonomousTownTeleporters.Arrival(new DbTeleport { RegionID = here.RegionId, X = entry.X, Y = entry.Y, Z = entry.Z }, 0);
            if (Vector2.DistanceSquared(new(bot.X, bot.Y), new(exitSpot.X, exitSpot.Y)) > BattlegroundExitRadius * BattlegroundExitRadius)
            {
                IssuePath(bot, exitSpot);
                SetStatus(bot, "Leaving the battleground", GoalText(), $"Walking to the {here.Name} exit portal");
                return true;
            }
            if (bot.InCombat) return false;
            Vector3 arrival = AutonomousTownTeleporters.Arrival(exit, 0);
            bot.StopMovingOnPath();
            bot.StopMoving();
            if (!bot.MoveTo((ushort)exit.RegionID, (int)arrival.X, (int)arrival.Y, (int)arrival.Z, (ushort)exit.Heading))
                return false;
            Log.Info($"AUTONOMOUS_BATTLEGROUND_EXIT bot={bot.Name} id={bot.DatabaseID} realm={GlobalConstants.RealmToName(bot.Realm)} level={bot.Level} " +
                     $"battleground={here.Name} destination=\"{exit.TeleportID}\"");
            bot.ForcePathReplot();
            AutonomousStuckWatchdog.MarkProgress(bot, eAutonomousProgressKind.Movement);
            AutonomousBotStatusPersistence.Queue(bot, true);
            ResetRouteOrderState();
            _nextPlanTick = 0;
            return true;
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<eRealm, DbTeleport> BattlegroundExits = new();

        private static DbTeleport BattlegroundExit(eRealm realm)
        {
            string location = realm switch
            {
                eRealm.Albion => "Castle Sauvage",
                eRealm.Midgard => "Svasud Faste",
                eRealm.Hibernia => "Druim Ligen",
                _ => null,
            };
            if (location == null) return null;
            return BattlegroundExits.GetOrAdd(realm, _ =>
                DOLDB<DbTeleport>.SelectObject(DB.Column("TeleportID").IsEqualTo(location)));
        }

        private void SetBattlegroundStatus(GameBot bot, BattlegroundBrackets.Bracket bracket, string activity, string detail, string target = "")
        {
            if (bot.PersistentRecord != null)
                bot.PersistentRecord.ObjectivePhase = activity;
            SetStatus(bot, activity, $"Battleground: {bracket.Name} (levels {bracket.MinLevel}-{bracket.MaxLevel})", detail,
                target, bracket.Name);
        }
    }
}
