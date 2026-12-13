using System;
using System.Linq;
using System.Numerics;
using DOL.GS.Keeps;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-07 (relic raid plan, C5a): the relic raid, one at a time on the server. The High King's call (C7) or the
    /// dashboard (C8) starts it; the raid core recruits the army (C4b), its siege event musters and marches (C4c), and this
    /// class drives the phases after it: siege, pickup, regroup outside the relic keep, march to the origin portal keep,
    /// crossing and muster at the home border keep, march to the home shrine, mount. Legs and leaders come from C4d/C4e.
    /// </summary>
    public static class RelicRaid
    {
        public enum Phase
        {
            Siege,
            Regroup,
            MarchToPortal,
            MusterHome,
            MarchHome,
        }

        public enum Outcome
        {
            Running,
            Success,
            Failure,
        }

        /// <summary>A bot carrier this near the home pad mounts the relic (the native mount radius).</summary>
        public const int MountRadius = 250;

        private sealed class State
        {
            public string RaidId;
            public eRealm Realm;
            public GameRelic Relic;
            public AbstractGameKeep Keep;
            public string TargetId;
            public AutonomousRvrStaging.BorderKeep Portal;
            public Vector3 Regroup;
            public Phase Phase;
            public long PhaseDeadline;
            public bool PickedUp;
            public GameLiving Carrier;
            public bool RecoveringRelic;
            /// <summary>The last carrier from outside the raid whose group was brought in (tried once per carrier).</summary>
            public GameBot JoinTried;
        }

        /// <summary>Owner 2026-12-08: at the regroup after the pickup a group counts as present within this of the carrier.</summary>
        public const float RegroupRadius = 4_000f;

        /// <summary>A group is around the carrier: its own group, or one whose living leader is in its region within the radius. Pure.</summary>
        public static bool AroundCarrier(bool carrierGroup, bool sameRegion, double distance, float radius) =>
            carrierGroup || sameRegion && distance <= radius;

        /// <summary>A carrier needs this many free backpack slots (owner M4).</summary>
        public const int CarrierFreeSlots = 2;

        /// <summary>
        /// Owner 2026-12-08: "l'esercito deve andare al portal keep senza aspettare nessuno. Stessa cosa anche dal regroup a casa fino
        /// al relic keep di casa": true for the raid's relic carrier on the march to the portal keep and on the march home (it skips
        /// the raid column hold, the help detours and the arrival wait; it still waits for its own group and a fighting column).
        /// </summary>
        public static bool CarrierLeadsMarch(GameLiving bot)
        {
            lock (Sync)
                return bot != null && _state != null && _state.Carrier == bot && CarrierMarchPhase(_state.Phase);
        }

        /// <summary>
        /// Owner 2026-12-08: "trova una soluzione". On the march to the portal keep the carrier, once this near its realm's porter,
        /// leaves the keep's exterior road (it ended outside the walls, 1,800 units from the leg point, and the raid stood still)
        /// and walks the ordinary path to the porter, as the frontier transport does.
        /// </summary>
        public const int PorterApproachRadius = 3_000;

        /// <summary>True for the raid's relic carrier on the march to the portal keep.</summary>
        public static bool CarrierMarchesToPortal(GameLiving bot)
        {
            lock (Sync)
                return bot != null && _state != null && _state.Carrier == bot && _state.Phase == Phase.MarchToPortal;
        }

        /// <summary>
        /// True for the raid's relic carrier on the march home. Owner 2026-12-09: the same exterior road stopped the carrier 1,800
        /// units from its home shrine's pad; within <see cref="PorterApproachRadius"/> of the pad it walks the ordinary path to it.
        /// </summary>
        public static bool CarrierMarchesHome(GameLiving bot)
        {
            lock (Sync)
                return bot != null && _state != null && _state.Carrier == bot && _state.Phase == Phase.MarchHome;
        }

        /// <summary>
        /// Owner 2026-12-09: a member of the carrier's group that crossed the porter after the carrier carries this mark; the carrier
        /// does not hold for it on its marches, and the mark ends once the member is back beside the carrier.
        /// </summary>
        public const string LateCrossingKey = "RelicRaidLateCrossing";

        /// <summary>The member crossed after the carrier when the carrier is already on the far side. Pure.</summary>
        public static bool CrossedAfterCarrier(bool carrierAlreadyThere) => carrierAlreadyThere;

        /// <summary>A late crosser does not hold the leading carrier; everyone else counts as before. Pure.</summary>
        public static bool HoldsTheCarrier(bool lateCrossing, bool carrierLeads) => !(lateCrossing && carrierLeads);

        /// <summary>The carrier walks straight to the porter (or the home pad) within <see cref="PorterApproachRadius"/>. Pure.</summary>
        public static bool WalksToPorter(double distanceToPorter) => distanceToPorter <= PorterApproachRadius;

        /// <summary>The phases where the carrier walks on without waiting for anyone. Pure.</summary>
        public static bool CarrierMarchPhase(Phase phase) => phase is Phase.MarchToPortal or Phase.MarchHome;

        /// <summary>
        /// Owner 2026-12-08: "la scelta del portatore: il primo che arriva la raccoglie". During a relic raid any bot of the raiding
        /// realm takes the raid's relic, the first to reach it, if it has <see cref="CarrierFreeSlots"/> free backpack slots (owner M4);
        /// a bot outside the raid may take it too (a party outside the raid stood on the Dun Lamfhota pad while the raid had no path
        /// up). A raiding bot ignores other relics on the same pad; everyone else follows the native rules.
        /// </summary>
        public static bool MayPickUp(GameBot bot, GameRelic relic)
        {
            State state;
            lock (Sync)
                state = _state;
            if (state == null || bot?.Realm != state.Realm)
                return true;
            if (relic != state.Relic)
                return RaidRoster.RaidOf(bot.Group) != state.RaidId;
            return MayTake(bot.Inventory?.CountSlots(false, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) ?? 0);
        }

        /// <summary>A bot of the raiding realm takes the raid's relic when it has room for it. Pure.</summary>
        public static bool MayTake(int freeSlots) => freeSlots >= CarrierFreeSlots;

        /// <summary>The raid's relic lying on the ground, for a bot of the raid that may take it; else null.</summary>
        public static GameRelic FallenRelic(GameBot bot)
        {
            GameRelic relic;
            lock (Sync)
                relic = _state?.Relic;
            return relic != null && relic.CurrentCarrier == null && !relic.IsMounted &&
                   relic.ObjectState == GameObject.eObjectState.Active && MayPickUp(bot, relic) &&
                   RaidRoster.RaidOf(bot?.Group) != null ? relic : null;
        }

        private static readonly object Sync = new();
        private static State _state;

        /// <summary>The raid under way, for the NPC and the dashboard: its relic, keep and phase; null when none.</summary>
        public static (string RaidId, string Relic, string Keep, Phase Phase)? Current
        {
            get
            {
                lock (Sync)
                    return _state == null ? null : (_state.RaidId, _state.Relic.Name, _state.Keep.Name, _state.Phase);
            }
        }

        /// <summary>
        /// Whether the realm could take this relic now: its own relic wherever it is mounted (a recovery); or an enemy relic on
        /// any enemy shrine, while the realm keeps its own relic of the same type at home (the classic pickup rule). A relic
        /// stolen by another realm is still on an enemy shrine, so a third realm may take it too. English, for the NPC.
        /// </summary>
        public static bool IsTakeable(eRealm realm, GameRelic relic, out string reason)
        {
            if (relic == null || realm is not (eRealm.Albion or eRealm.Midgard or eRealm.Hibernia))
            {
                reason = "Unknown relic or realm.";
                return false;
            }
            bool ownAtHome = RelicMgr.GetRelics().Any(r => r.OriginalRealm == realm && r.Realm == realm && r.RelicType == relic.RelicType && r.IsMounted);
            reason = TakeableReason(realm, relic.OriginalRealm, relic.IsMounted, relic.CurrentRelicPad?.Realm ?? eRealm.None, relic.RelicType, ownAtHome);
            return reason == null;
        }

        /// <summary>Why the realm cannot take the relic, or null when it can (see <see cref="IsTakeable"/>). Pure.</summary>
        public static string TakeableReason(eRealm realm, eRealm originalRealm, bool mounted, eRealm padRealm, eRelicType type, bool ownSameTypeAtHome)
        {
            if (originalRealm == realm)
                return !mounted ? "This relic is not on a shrine."
                    : padRealm == realm ? "This relic is already at home."
                    : padRealm == eRealm.None ? "This relic is not on a shrine."
                    : null;
            if (!mounted || padRealm == eRealm.None)
                return "This relic is not on a shrine.";
            if (padRealm == realm)
                return "This relic is already at home.";
            return ownSameTypeAtHome ? null : $"Your {type} relic is not at home.";
        }

        /// <summary>Starts a relic raid of the realm on this relic; the reason says why not (English, for the NPC).</summary>
        public static bool Start(eRealm realm, GameRelic relic, string starter, out string reason)
        {
            long now = GameLoop.GameLoopTime;
            if (!IsTakeable(realm, relic, out reason))
                return false;
            GameRelicPad pad = relic.CurrentRelicPad;
            AbstractGameKeep keep = GameServer.KeepManager.GetKeepsOfRegion(pad.CurrentRegionID).Where(k => k.IsRelic)
                .OrderBy(k => (long)(k.X - pad.X) * (k.X - pad.X) + (long)(k.Y - pad.Y) * (k.Y - pad.Y)).FirstOrDefault();
            if (keep == null)
            {
                reason = "The relic keep of this relic was not found.";
                return false;
            }
            if (!AutonomousRvrStaging.TryGetSiegeMuster(realm, keep.Region, out AutonomousRvrStaging.BorderKeep portal))
            {
                reason = "Your realm has no portal keep in that frontier.";
                return false;
            }
            lock (Sync)
            {
                if (_state != null)
                {
                    reason = $"A raid is already under way: {_state.Relic.Name}, {_state.Phase}.";
                    return false;
                }
            }
            if (!RaidSlot.TryBegin(eRaidKind.Relic, realm, out reason))
                return false;
            string raidId = $"relic-{GlobalConstants.RealmToName(realm).ToLowerInvariant()}-{relic.RelicType.ToString().ToLowerInvariant()}-{now}";
            int target = Math.Max(1, RaidProperties.RELIC_RAID_ATTACKERS);
            var plan = AutonomousBotGroupCoordinator.PlanRaidRecruitment(realm, portal.RegionId, portal.Position, target);
            if (plan.Groups == null)
            {
                RaidSlot.Abort();
                reason = $"Not enough warriors: only {plan.Available} of {target} can answer the call.";
                return false;
            }
            if (!AutonomousBotGroupCoordinator.CommitRaidRecruitment(raidId, plan, out reason))
            {
                RaidSlot.Abort();
                return false;
            }
            string targetId = $"rvr-keep-{keep.KeepID}";
            var objective = new AutonomousRvrEventLayer.LiveObjective(targetId, keep.Name, AutonomousRvrEventLayer.Intent.AssaultRelicKeep,
                keep.Realm, keep.Region, keep.X, keep.Y, keep.Z, true, 0, 0,
                keep.Guards.Values.Count(g => g.IsAlive), keep.Doors.Values.Count(d => d.IsAlive && d.State == eDoorState.Closed));
            if (!AutonomousRvrEventLayer.StartRaidEvent(objective, realm, raidId, AutonomousBotGroupCoordinator.RaidForces(raidId, plan.King), now, out reason,
                    objectName: relic.Name))
            {
                foreach (Group group in RaidRoster.GroupsOf(raidId))
                    AutonomousBotGroupCoordinator.ReleaseRaidGroup(group, "The relic raid could not open its siege");
                RaidSlot.Abort();
                return false;
            }
            lock (Sync)
                _state = new State
                {
                    RaidId = raidId, Realm = realm, Relic = relic, Keep = keep, TargetId = targetId, Portal = portal,
                    Regroup = RegroupPoint(keep), Phase = Phase.Siege,
                };
            // Owner 2026-12-08: doors already open when the raid starts (broken by an earlier raid) apply the all-doors rule now.
            Keeps.RelicKeepDoors.Refresh(keep);
            string realmName = GlobalConstants.RealmToName(realm);
            RealmEventNotices.Queue(targetId, realm, $"The call goes out. Our army gathers at the portal keep, then marches on {keep.Name} for {relic.Name}!");
            RealmEventNotices.Queue(targetId, keep.Realm, $"{realmName} gathers a relic raid against {keep.Name}! Guard {relic.Name}!");
            Log($"RELIC_RAID_STARTED raid={raidId} realm={realmName} relic=\"{relic.Name}\" keep=\"{keep.Name}\" starter=\"{starter}\" " +
                $"groups={RaidRoster.GroupsOf(raidId).Length} available={plan.Available} king=\"{plan.King?.Name}\"");
            reason = $"The call goes out. Your army gathers here: {relic.Name} at {keep.Name}.";
            return true;
        }

        /// <summary>
        /// Owner 2026-12-07 (C8): the relic a dashboard test raid on a relic keep goes for - the keep realm's own relic on the
        /// pad nearest the keep. Owner 2026-12-09: the acting realm's own relic first, when it is mounted there (a recovery).
        /// A third realm's relic held on that pad is the last fallback. Null when none is there.
        /// </summary>
        public static GameRelic RelicOfKeep(AbstractGameKeep keep, eRealm actingRealm)
        {
            if (keep == null)
                return null;
            GameRelicPad pad = RelicMgr.GetPadsSnapshot().Where(p => p.CurrentRegionID == keep.Region)
                .OrderBy(p => (long)(p.X - keep.X) * (p.X - keep.X) + (long)(p.Y - keep.Y) * (p.Y - keep.Y)).FirstOrDefault();
            return pad == null ? null : RaidTargetOnPad(pad.MountedRelics, relic => relic.OriginalRealm, pad.Realm, actingRealm);
        }

        /// <summary>
        /// The acting realm's own relic on another realm's pad, else the pad realm's own relic, else a relic stolen from a
        /// third realm and held there. Pure.
        /// </summary>
        public static T RaidTargetOnPad<T>(System.Collections.Generic.IEnumerable<T> mounted, Func<T, eRealm> originalRealm, eRealm padRealm,
            eRealm actingRealm) where T : class =>
            (actingRealm != padRealm ? OwnRelic(mounted, originalRealm, actingRealm) : null)
            ?? OwnRelic(mounted, originalRealm, padRealm)
            ?? (actingRealm != padRealm ? StolenRelic(mounted, originalRealm, padRealm) : null);

        /// <summary>The relic of the pad's own realm among those mounted on it. Pure.</summary>
        public static T OwnRelic<T>(System.Collections.Generic.IEnumerable<T> mounted, Func<T, eRealm> originalRealm, eRealm padRealm) where T : class =>
            (mounted ?? []).FirstOrDefault(relic => relic != null && originalRealm(relic) == padRealm);

        /// <summary>A relic on the pad that does not belong to the pad realm, i.e. one stolen and held there. Pure.</summary>
        public static T StolenRelic<T>(System.Collections.Generic.IEnumerable<T> mounted, Func<T, eRealm> originalRealm, eRealm padRealm) where T : class =>
            (mounted ?? []).FirstOrDefault(relic => relic != null && originalRealm(relic) != padRealm);

        /// <summary>The dashboard's state of a relic keep while a raid on it runs ("Relic raid - Regroup"); null otherwise.</summary>
        public static string StateOfKeep(AbstractGameKeep keep)
        {
            lock (Sync)
                return _state != null && keep != null && _state.Keep == keep ? $"Relic raid - {_state.Phase}" : null;
        }

        /// <summary>
        /// Owner 2026-12-08: the dashboard's STOP on the relic keep under a raid. The raid ends as failed through the usual end (its
        /// groups are released on the next pulse), with no wait before the next raid. Called from the coordinator's serial pulse.
        /// </summary>
        public static bool Stop(AbstractGameKeep keep, out string reason)
        {
            State state;
            lock (Sync)
                state = _state;
            if (state == null || keep == null || state.Keep != keep)
            {
                reason = "No relic raid is running on this keep.";
                return false;
            }
            RaidLifecycle.MarkStopped(state.RaidId);
            if (!Finish(state, false, "Relic raid stopped from the dashboard", GameLoop.GameLoopTime))
            {
                // The raid had already ended on its own (its end is queued): it keeps its own outcome and wait.
                RaidLifecycle.UnmarkStopped(state.RaidId);
                reason = "No relic raid is running on this keep.";
                return false;
            }
            reason = $"The relic raid on {keep.Name} was stopped: its groups are released, and a new raid may start at once.";
            return true;
        }

        /// <summary>
        /// Owner 2026-12-08: the raid's own phase and time left for the dashboard's row of the relic keep; a negative time means the
        /// phase has no deadline. Null when no raid runs on the keep.
        /// </summary>
        public static (string Phase, long RemainingMilliseconds)? DashboardPhase(AbstractGameKeep keep, long now)
        {
            State state;
            lock (Sync)
                state = _state;
            if (state == null || keep == null || state.Keep != keep)
                return null;
            var info = AutonomousRvrEventLayer.GetRaidEventInfo(state.RaidId);
            return PhaseView(state.Phase, info?.Marching == true, info?.MusterDeadlineTick ?? 0, info?.MarchTick ?? 0,
                info?.BattleStarted == true, info?.BattleStartedTick ?? 0, state.PhaseDeadline, now,
                Math.Max(1, RaidProperties.RAID_MARCH_MINUTES) * 60_000L, Math.Max(1, RaidProperties.RELIC_RAID_SIEGE_MINUTES) * 60_000L);
        }

        /// <summary>
        /// The phase text and time left of a raid phase, from the deadlines the raid really uses (the muster deadline with its
        /// extensions, the march limit, the siege time, the regroup and home muster deadlines). -1: no deadline. Pure.
        /// </summary>
        public static (string Phase, long RemainingMilliseconds) PhaseView(Phase phase, bool marching, long musterDeadline, long marchTick,
            bool battleStarted, long battleStartedTick, long phaseDeadline, long now, long marchMilliseconds, long siegeMilliseconds)
        {
            static long Left(long deadline, long now) => Math.Max(0, deadline - now);
            return phase switch
            {
                Phase.Siege when battleStarted => ("Battle", Left(battleStartedTick + siegeMilliseconds, now)),
                Phase.Siege when marching => ("Marching", marchTick > 0 ? Left(marchTick + marchMilliseconds, now) : -1),
                Phase.Siege => ("Muster", musterDeadline > 0 ? Left(musterDeadline, now) : -1),
                Phase.Regroup => ("Regroup", phaseDeadline == long.MaxValue ? -1 : Left(phaseDeadline, now)),
                Phase.MusterHome => ("Home muster", phaseDeadline == long.MaxValue ? -1 : Left(phaseDeadline, now)),
                Phase.MarchToPortal => ("March to portal", -1),
                Phase.MarchHome => ("March home", -1),
                _ => (phase.ToString(), -1),
            };
        }

        /// <summary>The raid core forgets the raid once its end ran (groups released, slot waiting).</summary>
        public static void Forget(string raidId)
        {
            lock (Sync)
                if (_state?.RaidId == raidId)
                    _state = null;
        }

        /// <summary>
        /// Success when the relic is mounted on a pad of the raiding realm after the pickup; failure when, after the pickup, it is
        /// mounted on any other realm's pad (it went back home after 20 minutes on the ground, or another realm took it). Pure.
        /// </summary>
        public static Outcome Evaluate(bool pickedUp, bool mounted, eRealm padRealm, eRealm raider)
        {
            if (!pickedUp || !mounted)
                return Outcome.Running;
            return padRealm == raider ? Outcome.Success : Outcome.Failure;
        }

        /// <summary>
        /// A muster of the survivors (owner Q3/Q4, T2/T3): it leaves once every surviving group is there or at its deadline; with no
        /// surviving group (the carrier goes on alone, Q8) it leaves at once. Pure.
        /// </summary>
        public static bool SurvivorMusterLeaves(int present, int survivors, long nowTick, long deadlineTick) =>
            survivors <= 0 || present >= survivors || nowTick >= deadlineTick;

        /// <summary>Owner 2026-12-08: "bastano 4 gruppi, non servono tutti": the home muster leaves with this many groups present.</summary>
        public const int HomeMusterGroups = 4;

        /// <summary>
        /// The home muster: it leaves with <see cref="HomeMusterGroups"/> groups (all, when fewer survive) or at its deadline, and
        /// never without the carrier. Owner 2026-12-09: "Raduno a casa deve valere per il portatore, non può finire senza di lui": groups
        /// already at home made it end before the carrier crossed (4/27 at 19:22, 4/30 at 21:49). Pure.
        /// </summary>
        public static bool HomeMusterLeaves(bool carrierThere, int present, int survivors, long nowTick, long deadlineTick) =>
            carrierThere && SurvivorMusterLeaves(present, Math.Min(survivors, HomeMusterGroups), nowTick, deadlineTick);

        /// <summary>The carrier is at the home muster: in its region, within <see cref="RegroupRadius"/> of its point. Pure.</summary>
        public static bool CarrierAtHomeMuster(bool sameRegion, double distance) => sameRegion && distance <= RegroupRadius;

        /// <summary>The raid's turn: called by the coordinator's pulse outside every lock.</summary>
        public static void Pulse(long now)
        {
            State state;
            lock (Sync)
                state = _state;
            if (state == null)
                return;
            var info = AutonomousRvrEventLayer.GetRaidEventInfo(state.RaidId);
            if (info == null)
                return; // the event ended; RaidLifecycle releases the groups and forgets the raid
            GameRelic relic = state.Relic;
            switch (Evaluate(state.PickedUp, relic.IsMounted, relic.CurrentRelicPad?.Realm ?? eRealm.None, state.Realm))
            {
                case Outcome.Success:
                    Finish(state, true, $"Relic raid succeeded: {relic.Name} is mounted at home", now);
                    return;
                case Outcome.Failure:
                    Finish(state, false, $"Relic raid failed: {relic.Name} was mounted by {GlobalConstants.RealmToName(relic.CurrentRelicPad?.Realm ?? eRealm.None)}", now);
                    return;
            }
            GameLiving carrier = relic.CurrentCarrier;
            bool ourCarrier = carrier != null && carrier.Realm == state.Realm && carrier.IsAlive;
            // Owner 2026-12-08: a bot carrier from outside the raid brings its group into the raid before it leads the army.
            if (ourCarrier && carrier is GameBot carrierBot && carrierBot != state.JoinTried &&
                RaidRoster.RaidOf(carrierBot.Group) != state.RaidId)
                JoinCarrierGroup(state, carrierBot);
            if (state.Phase == Phase.Siege)
            {
                if (!ourCarrier)
                {
                    long siege = Math.Max(1, RaidProperties.RELIC_RAID_SIEGE_MINUTES) * 60_000L;
                    long march = Math.Max(1, RaidProperties.RAID_MARCH_MINUTES) * 60_000L;
                    if (info.BattleStarted && now - info.BattleStartedTick >= siege)
                        Finish(state, false, $"Relic raid failed: the siege of {state.Keep.Name} ran out of time", now);
                    else if (!info.BattleStarted && info.MarchTick > 0 && now - info.MarchTick >= march)
                        Finish(state, false, $"Relic raid failed: the army did not reach {state.Keep.Name} in time", now);
                    return;
                }
                state.PickedUp = true;
                state.Carrier = carrier;
                Log($"RELIC_RAID_CARRIER raid={state.RaidId} carrier=\"{carrier.Name}\" player={carrier is GamePlayer}");
                EnterPhase(state, Phase.Regroup, now);
            }
            // Carrier changes: a bot carrier heads the column, a player carrier is escorted wherever they go.
            if (ourCarrier && carrier != state.Carrier)
            {
                state.Carrier = carrier;
                state.RecoveringRelic = false;
                Log($"RELIC_RAID_CARRIER raid={state.RaidId} carrier=\"{carrier.Name}\" player={carrier is GamePlayer}");
                IssueLeg(state, now);
            }
            else if (!ourCarrier && !relic.IsMounted && relic.ObjectState == GameObject.eObjectState.Active && !state.RecoveringRelic)
            {
                // Dropped on the ground: the army goes to the relic; whoever of the realm picks it up leads on.
                state.Carrier = null;
                state.RecoveringRelic = true;
                AutonomousRvrEventLayer.SetRaidArmyLeader(state.RaidId, null, null);
                AutonomousRvrEventLayer.SetRaidLeg(state.RaidId, AutonomousRvrEventLayer.RaidLegKind.March, $"the fallen {relic.Name}",
                    relic.CurrentRegionID, relic.X, relic.Y, relic.Z, now);
                Log($"RELIC_RAID_RELIC_DROPPED raid={state.RaidId} at={relic.CurrentRegionID}:{relic.X},{relic.Y},{relic.Z}");
                return;
            }
            if (!ourCarrier || carrier is GamePlayer)
                return; // waiting for a pickup, or escorting a player who decides the way
            var leg = AutonomousRvrEventLayer.GetRaidLegStatus(state.RaidId, now);
            switch (state.Phase)
            {
                case Phase.Regroup:
                {
                    // Owner 2026-12-08: the groups around the carrier leave with it, at the latest after the regroup limit (3 minutes);
                    // the others are released. The fixed regroup point counted only leaders within 600 units that had reported in the
                    // last 15 seconds, and leaders fighting near the keep never did: on 2026-12-08 nine of ten groups were released
                    // after ten minutes and the carrier's group marched alone.
                    // Owner 2026-12-08 (later): "i gruppi devono partire con i presenti!!! No rilasciati!!": nobody leaves the raid here;
                    // the groups not around the carrier stay in it and follow the march.
                    string[] around = AutonomousBotGroupCoordinator.RaidForcesAround(state.RaidId, carrier, RegroupRadius);
                    if (!SurvivorMusterLeaves(around.Length, info.Forces.Length, now, state.PhaseDeadline))
                        return;
                    Log($"RELIC_RAID_REGROUP_LEAVES raid={state.RaidId} around={around.Length}/{info.Forces.Length} carrier=\"{carrier.Name}\"");
                    EnterPhase(state, Phase.MarchToPortal, now);
                    return;
                }
                case Phase.MusterHome:
                    // Owner 2026-12-08: the home muster leaves with those present too; the missing groups stay in the raid.
                    // Owner 2026-12-09: only once the carrier is there (no muster site: as before, no carrier check).
                    ArmyMusterPoints.Site musterSite = ArmyMusterPoints.BorderSite(state.Realm);
                    Vector3 musterAt = ArmyMusterPoints.Position(musterSite);
                    bool carrierThere = musterSite == null || CarrierAtHomeMuster(carrier.CurrentRegionID == musterSite.Region,
                        Vector2.Distance(new(carrier.X, carrier.Y), new(musterAt.X, musterAt.Y)));
                    if (leg == null || !HomeMusterLeaves(carrierThere, leg.GroupsPresent, info.Forces.Length, now, state.PhaseDeadline))
                        return;
                    Log($"RELIC_RAID_HOME_MUSTER_LEAVES raid={state.RaidId} present={leg.GroupsPresent}/{info.Forces.Length} carrier=\"{carrier.Name}\"");
                    EnterPhase(state, Phase.MarchHome, now);
                    return;
                case Phase.MarchToPortal:
                    // The column reached the portal keep (or the carrier already crossed home): muster at the home border keep.
                    if (leg is { Arrived: true } || AutonomousRvrStaging.TryGetBorderKeep(state.Realm, out var border) && carrier.CurrentRegionID == border.RegionId)
                        EnterPhase(state, Phase.MusterHome, now);
                    return;
                case Phase.MarchHome:
                    GameRelicPad home = HomePad(state);
                    if (home != null && carrier.IsWithinRadius(home, MountRadius))
                        relic.RelicPadTakesOver(home, false);
                    return;
            }
        }

        private static void JoinCarrierGroup(State state, GameBot carrier)
        {
            state.JoinTried = carrier;
            var joined = AutonomousBotGroupCoordinator.JoinCarrierGroup(state.RaidId, carrier, out string reason);
            if (joined is { } force && AutonomousRvrEventLayer.AddRaidForce(state.RaidId, force.ForceId, force.Members))
                Log($"RELIC_RAID_CARRIER_GROUP_JOINED raid={state.RaidId} carrier=\"{carrier.Name}\" force={force.ForceId} members={force.Members}");
            else
                Log($"RELIC_RAID_CARRIER_GROUP_NOT_JOINED raid={state.RaidId} carrier=\"{carrier.Name}\" reason=\"{reason ?? "the raid event is gone"}\"");
        }

        private static void EnterPhase(State state, Phase phase, long now)
        {
            state.Phase = phase;
            state.PhaseDeadline = phase switch
            {
                Phase.Regroup => now + Math.Max(1, RaidProperties.RELIC_RAID_REGROUP_MINUTES) * 60_000L,
                Phase.MusterHome => now + Math.Max(1, RaidProperties.RELIC_RAID_HOME_MUSTER_MINUTES) * 60_000L,
                _ => long.MaxValue,
            };
            RealmEventRecords.Progress(state.TargetId, phase.ToString(), $"Relic raid {state.RaidId}: {phase}", 0, 0);
            Log($"RELIC_RAID_PHASE raid={state.RaidId} phase={phase}");
            IssueLeg(state, now);
        }

        /// <summary>Gives the army the leg of its phase and sets its head: the bot carrier, or an escort of the player carrier.</summary>
        private static void IssueLeg(State state, long now)
        {
            GameLiving carrier = state.Carrier ?? state.Relic.CurrentCarrier;
            if (carrier is GamePlayer player)
            {
                AutonomousRvrEventLayer.SetRaidArmyLeader(state.RaidId, null, null);
                AutonomousRvrEventLayer.SetRaidEscortLeg(state.RaidId, player.Name, player, now);
                return;
            }
            if (carrier is GameBot bot)
                AutonomousRvrEventLayer.SetRaidArmyLeader(state.RaidId, bot, AutonomousBotGroupCoordinator.RvrForceId(bot));
            switch (state.Phase)
            {
                case Phase.Regroup:
                    // Owner 2026-12-12: legs at a keep (relic keep, portal outpost, border keep) keep the keep approach (atKeep).
                    AutonomousRvrEventLayer.SetRaidLeg(state.RaidId, AutonomousRvrEventLayer.RaidLegKind.Muster, $"outside {state.Keep.Name}",
                        state.Keep.Region, (int)state.Regroup.X, (int)state.Regroup.Y, (int)state.Regroup.Z, now, atKeep: true);
                    break;
                case Phase.MarchToPortal:
                    AutonomousRvrEventLayer.SetRaidLeg(state.RaidId, AutonomousRvrEventLayer.RaidLegKind.March, state.Portal.Name,
                        state.Portal.RegionId, (int)state.Portal.Position.X, (int)state.Portal.Position.Y, (int)state.Portal.Position.Z, now,
                        atKeep: true);
                    break;
                case Phase.MusterHome:
                    // Owner 2026-12-08: the home muster is round the border keep's placeholder (its frontier side).
                    if (ArmyMusterPoints.BorderSite(state.Realm) is { } border)
                    {
                        Vector3 musterPoint = ArmyMusterPoints.Position(border);
                        AutonomousRvrEventLayer.SetRaidLeg(state.RaidId, AutonomousRvrEventLayer.RaidLegKind.Muster, border.Name,
                            border.Region, (int)musterPoint.X, (int)musterPoint.Y, (int)musterPoint.Z, now, atKeep: true);
                    }
                    break;
                case Phase.MarchHome:
                    GameRelicPad home = HomePad(state);
                    if (home != null)
                        AutonomousRvrEventLayer.SetRaidCarrierLeg(state.RaidId, home.Name, home.CurrentRegionID, home.X, home.Y, home.Z, now);
                    break;
            }
        }

        private static GameRelicPad HomePad(State state) => RelicMgr.GetPadsSnapshot().FirstOrDefault(pad =>
            pad.Realm == state.Realm && pad.PadType == state.Relic.RelicType && pad.MountedRelics.Count < 3);

        /// <summary>Ends the raid's event; false when it had already ended (nothing is announced then).</summary>
        private static bool Finish(State state, bool success, string reason, long now)
        {
            if (!AutonomousRvrEventLayer.EndRaidEvent(state.RaidId, success, reason, now))
                return false;
            if (!success)
                RealmEventNotices.Queue(state.TargetId, state.Realm,
                    $"The relic raid has failed. {state.Relic.Name} is lost to us.");
            Log($"RELIC_RAID_ENDED raid={state.RaidId} success={success} reason=\"{reason}\"");
            return true;
        }

        /// <summary>
        /// Owner 2026-12-08: the regroup point is the relic keep's muster placeholder (ArmyMusterPoints): placed once 2000 units
        /// outside gate 1 and saved, moved by a GM when needed. Before, it was recomputed 2500 units out on every raid.
        /// </summary>
        private static Vector3 RegroupPoint(AbstractGameKeep keep) =>
            ArmyMusterPoints.RelicKeepSite(keep) is { } site ? ArmyMusterPoints.Position(site) : new(keep.X, keep.Y, keep.Z);

        private static void Log(string message)
        {
            var log = DOL.Logging.LoggerManager.Create(typeof(RelicRaid));
            if (log.IsInfoEnabled)
                log.Info(message);
        }
    }
}
