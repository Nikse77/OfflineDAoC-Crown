using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-11 (dragon raid plan, C5): the realm's army hunts its own realm's dragon, one raid at a time on the server. The
    /// High King's call (C6) or the dashboard (C7) starts it. It runs on the relic raid's core: the slot, the recruitment, the raid
    /// event's opening muster (at the inland hub's placeholder) and march (to the placeholder before the lair). This class waits there
    /// for the dragon to land, sends the army at it with an engage leg, and ends the raid: success when the dragon dies in the
    /// fight; failure when the army does not reach the lair in time, when it is wiped out, or when the dragon dies before the fight.
    /// </summary>
    public static class DragonRaid
    {
        public enum Phase
        {
            /// <summary>The opening muster and the march to the lair (the raid event's own work).</summary>
            Gather,
            /// <summary>Before the lair, waiting for the dragon to land.</summary>
            Wait,
            /// <summary>The army attacks the dragon.</summary>
            Fight,
            /// <summary>
            /// Owner 2026-12-19 ("vorrei che festeggiassero per 20 secondi con emote festose e balletti rimanendo sparpagliati"):
            /// the dragon is slain; the army stays where it fought and celebrates before the raid ends.
            /// </summary>
            Celebrate,
        }

        /// <summary>Owner 2026-12-19: the army celebrates this long after the dragon's death...</summary>
        public const long CelebrationMilliseconds = 20_000;

        /// <summary>...and the raid ends at the latest this long after it ("al più dopo 1 minuto il raid va sciolto").</summary>
        public const long CelebrationMaxMilliseconds = 60_000;

        /// <summary>Each celebrating bot shows a festive emote every 4 to 6 seconds (the emotes' own gap is 4 s).</summary>
        public const int CheerMinGapMilliseconds = 4_000, CheerMaxGapMilliseconds = 6_000;

        /// <summary>The dragon is at home within this distance of its lair (the old expedition's rule).</summary>
        public const int LairRadius = 2_000;

        /// <summary>Owner 2026-12-13: milliseconds the army holds at the last marker inside the lair before engaging. Pure.</summary>
        public static long InnerBuffMilliseconds(int seconds) => Math.Max(0, seconds) * 1000L;

        /// <summary>
        /// Owner 2026-12-11 (c): raid bots alive within this distance of the dragon count as the army still fighting. Owner: 7,000, so
        /// that every post before a lair (3,850 to 5,700 units from its dragon) lies inside it.
        /// </summary>
        public const int WipeRadius = 7_000;

        /// <summary>Owner 2026-12-11 (c): the raid fails when fewer than this share (per cent) of the army that marched is still there...</summary>
        public const int WipePercent = 25;

        /// <summary>...for this long in a row.</summary>
        public const long WipeMilliseconds = 60_000;

        /// <summary>The wipe is not judged before the army has had this long to reach the dragon from the post before the lair.</summary>
        public const long FightGraceMilliseconds = 120_000;

        /// <summary>The roster of a raid that killed its dragon keeps the loot this long (the death callback can follow the end).</summary>
        public const long CompletedLootMilliseconds = 60_000;

        private sealed class State
        {
            public string RaidId;
            public eRealm Realm;
            public GameNPC Dragon;
            public string TargetId;
            public ArmyMusterPoints.Site Front;
            public ArmyMusterPoints.Site Inner;
            public bool InnerLegSet;
            /// <summary>Owner 2026-12-13: after a takeoff the army goes back to the inner marker and waits there.</summary>
            public bool ReenterInner;
            public Phase Phase;
            public long PhaseSince;
            public int ArmySize;
            public long WipeSince;
            /// <summary>Owner 2026-12-15: DRAGON_RAID_POSITIONED was logged for this engage.</summary>
            public bool PositionedLogged;
            public readonly RealmRaidLootOwner.Ledger Ledger = new();
            /// <summary>Owner 2026-12-19: when each bot shows its next festive emote (Celebrate phase; the pulse is serial).</summary>
            public readonly Dictionary<GameBot, long> NextCheer = new();
            /// <summary>The realm's players near the dragon when it died, kept for the loot after the end (the corpse may be gone).</summary>
            public GamePlayer[] PlayersAtDeath = [];
        }

        private sealed record FinishedLoot(GameNPC Dragon, GameBot[] Members, GamePlayer[] Players, RealmRaidLootOwner.Ledger Ledger,
            long Expires);

        private static readonly object Sync = new();
        private static State _state;
        private static FinishedLoot _finished;
        // Owner 2026-12-11 (C7): each realm's dragon as last found, also while it is dead and respawning (for the dashboard).
        private static readonly GameNPC[] Known = new GameNPC[4];

        /// <summary>The prefix of a dragon raid's state on the dashboard ("Dragon raid - Fight").</summary>
        public const string DashboardStatePrefix = "Dragon raid";

        /// <summary>One dragon's row on the dashboard's events tab.</summary>
        public sealed record DashboardRow(string Id, string Name, eRealm Realm, string State, string Location, string Forces,
            long RespawnMilliseconds, long PhaseRemainingMilliseconds, string Phase);

        /// <summary>The raid under way, for the NPC and the dashboard: its realm, dragon and phase; null when none.</summary>
        public static (string RaidId, eRealm Realm, string Dragon, Phase Phase)? Current
        {
            get
            {
                lock (Sync)
                    return _state == null ? null : (_state.RaidId, _state.Realm, _state.Dragon?.Name, _state.Phase);
            }
        }

        /// <summary>The name of the realm's dragon, also while it is dead (for the herald's refusal). Pure.</summary>
        public static string DragonName(eRealm realm) => realm switch
        {
            eRealm.Albion => "Golestandt",
            eRealm.Midgard => "Gjalpinulva",
            eRealm.Hibernia => "Cuuldurach",
            _ => null,
        };

        /// <summary>The region of the realm's dragon. Pure.</summary>
        public static ushort DragonRegion(eRealm realm) => realm switch
        {
            eRealm.Albion => 1,
            eRealm.Midgard => 100,
            eRealm.Hibernia => 200,
            _ => 0,
        };

        /// <summary>The dashboard's id of the realm's dragon row ("dragon-albion"); null for no realm. Pure.</summary>
        public static string RowId(eRealm realm) => realm switch
        {
            eRealm.Albion => "dragon-albion",
            eRealm.Midgard => "dragon-midgard",
            eRealm.Hibernia => "dragon-hibernia",
            _ => null,
        };

        /// <summary>The realm of a dashboard dragon row id; eRealm.None for any other id. Pure.</summary>
        public static eRealm RealmOfRowId(string id) => id switch
        {
            "dragon-albion" => eRealm.Albion,
            "dragon-midgard" => eRealm.Midgard,
            "dragon-hibernia" => eRealm.Hibernia,
            _ => eRealm.None,
        };

        /// <summary>
        /// The dashboard's row id for a raid event's target ("raid-dragon-albion" gives "dragon-albion"), so that the raid's bots are
        /// listed under the dragon's row; any other target is returned as it is. Pure.
        /// </summary>
        public static string RowIdOfTarget(string targetId) =>
            targetId != null && targetId.StartsWith("raid-dragon-", StringComparison.Ordinal) && RealmOfRowId(targetId.Substring(5)) != eRealm.None
                ? targetId.Substring(5) : targetId;

        /// <summary>
        /// The phase text and time left of a dragon raid for the dashboard, from the deadlines the raid really uses (the opening
        /// muster's deadline, the march limit); -1: the phase has no deadline (waiting for the landing, the fight). Pure.
        /// </summary>
        public static (string Phase, long RemainingMilliseconds) PhaseView(Phase phase, bool marching, long musterDeadline, long marchTick,
            long now, long marchMilliseconds)
        {
            static long Left(long deadline, long now) => Math.Max(0, deadline - now);
            return phase switch
            {
                Phase.Gather when marching => ("Marching", marchTick > 0 ? Left(marchTick + marchMilliseconds, now) : -1),
                Phase.Gather => ("Muster", musterDeadline > 0 ? Left(musterDeadline, now) : -1),
                Phase.Wait => ("Waiting for landing", -1),
                Phase.Celebrate => ("Celebration", -1),
                _ => ("Battle", -1),
            };
        }

        /// <summary>
        /// Owner 2026-12-11 (C7): the three dragons' rows for the dashboard: the raid's phase while one runs on the dragon, else
        /// "Available", "Respawning" (with its time) or "Encounter unavailable".
        /// </summary>
        public static DashboardRow[] DashboardRows(long now)
        {
            State state;
            lock (Sync)
                state = _state;
            var info = state == null ? null : AutonomousRvrEventLayer.GetRaidEventInfo(state.RaidId);
            return new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia }.Select(realm =>
            {
                GameNPC dragon = KnownDragon(realm);
                string name = dragon?.Name ?? DragonName(realm);
                string location = dragon?.CurrentZone?.Description ?? name;
                if (state != null && state.Realm == realm)
                {
                    var view = PhaseView(state.Phase, info?.Marching == true, info?.MusterDeadlineTick ?? 0, info?.MarchTick ?? 0, now,
                        Math.Max(1, RaidProperties.RAID_MARCH_MINUTES) * 60_000L);
                    return new DashboardRow(RowId(realm), name, realm, $"{DashboardStatePrefix} - {state.Phase}", location,
                        $"{ArmyBots(state.RaidId).Length} bots in the army", 0, view.RemainingMilliseconds, view.Phase);
                }
                long respawn = dragon != null && !dragon.IsAlive ? dragon.RespawnRemainingMilliseconds : 0;
                string idle = dragon == null ? "Encounter unavailable"
                    : dragon.IsAlive && dragon.ObjectState == GameObject.eObjectState.Active ? "Available"
                    : respawn > 0 ? "Respawning" : "Encounter unavailable";
                return new DashboardRow(RowId(realm), name, realm, idle, location, "", respawn, 0, "");
            }).ToArray();
        }

        /// <summary>The realm's dragon as last found in its region, also while it respawns; found again once it left the world.</summary>
        private static GameNPC KnownDragon(eRealm realm)
        {
            int index = (int)realm;
            if (index < 1 || index > 3)
                return null;
            GameNPC known = Volatile.Read(ref Known[index]);
            if (known != null && (known.ObjectState == GameObject.eObjectState.Active || known.IsRespawning))
                return known;
            known = WorldMgr.GetRegion(DragonRegion(realm))?.Objects.OfType<GameNPC>().FirstOrDefault(npc => IsDragonOf(realm, npc));
            Volatile.Write(ref Known[index], known);
            return known;
        }

        /// <summary>
        /// Owner 2026-12-11 (C7): the dashboard's STOP on the realm's dragon raid. The raid ends as failed through the usual end (its
        /// groups are released on the next pulse), with no wait before the next raid. Called from the coordinator's serial pulse.
        /// </summary>
        public static bool Stop(eRealm realm, out string reason)
        {
            State state;
            lock (Sync)
                state = _state;
            string name = DragonName(realm) ?? "this dragon";
            if (state == null || state.Realm != realm)
            {
                reason = $"No dragon raid is running on {name}.";
                return false;
            }
            // Owner 2026-12-19: a STOP during the celebration ends it as the success it is (the dragon is slain, its wait applies).
            bool slain = state.Phase == Phase.Celebrate;
            if (!slain)
                RaidLifecycle.MarkStopped(state.RaidId);
            if (!Finish(state, slain, slain
                    ? $"Dragon raid succeeded: {state.Dragon?.Name} is slain (celebration ended from the dashboard)"
                    : "Dragon raid stopped from the dashboard", GameLoop.GameLoopTime))
            {
                // The raid had already ended on its own (its end is queued): it keeps its own outcome and wait.
                if (!slain)
                    RaidLifecycle.UnmarkStopped(state.RaidId);
                reason = $"No dragon raid is running on {name}.";
                return false;
            }
            reason = slain
                ? $"The celebration of {name}'s fall was ended: the groups are released."
                : $"The dragon raid on {name} was stopped: its groups are released, and a new raid may start at once.";
            return true;
        }

        /// <summary>The realm's dragon when it is alive in the world; null while it is dead (respawning).</summary>
        public static GameNPC FindDragon(eRealm realm) =>
            WorldMgr.GetRegion(DragonRegion(realm))?.Objects.OfType<GameNPC>().FirstOrDefault(npc => IsDragonOf(realm, npc) &&
                npc.IsAlive && npc.ObjectState == GameObject.eObjectState.Active);

        private static bool IsDragonOf(eRealm realm, GameNPC npc) => realm switch
        {
            eRealm.Albion => npc is AlbGolestandt,
            eRealm.Midgard => npc is MidGjalpinulva,
            eRealm.Hibernia => npc is HibCuuldurach,
            _ => false,
        };

        /// <summary>
        /// Whether the dragon counts as landed: not flying, and at home by its lair or fighting (the old expedition's rule). Pure.
        /// </summary>
        public static bool Landed(bool flying, bool nearLair, bool inCombat) => !flying && (nearLair || inCombat);

        /// <summary>Owner 2026-12-11 (b): the dragon took off again during the fight: flying and not fighting. Pure.</summary>
        public static bool TookOff(bool flying, bool inCombat) => flying && !inCombat;

        /// <summary>Owner 2026-12-11 (c): fewer than <see cref="WipePercent"/>% of the army that marched is near the dragon. Pure.</summary>
        public static bool ArmyWipedOut(int nearAlive, int armySize) => armySize > 0 && nearAlive * 100 < armySize * WipePercent;

        /// <summary>The army has not reached the lair within the march time (no deadline before the march order). Pure.</summary>
        public static bool MarchTimedOut(long marchTick, bool arrived, long now, long marchMilliseconds) =>
            marchTick > 0 && !arrived && now - marchTick >= marchMilliseconds;

        /// <summary>Owner 2026-12-11 (a): the dragon's death is a success only when the army was fighting it. Pure.</summary>
        public static bool DeathIsSuccess(Phase phase) => phase == Phase.Fight;

        /// <summary>
        /// Owner 2026-12-19: the celebration ends once it has lasted <see cref="CelebrationMilliseconds"/> and no raider fights any
        /// more, and in any case after <see cref="CelebrationMaxMilliseconds"/>. Pure.
        /// </summary>
        public static bool CelebrationOver(long sinceDeath, bool anyFighting) =>
            sinceDeath >= CelebrationMaxMilliseconds || sinceDeath >= CelebrationMilliseconds && !anyFighting;

        /// <summary>Starts the realm's dragon raid, or explains in English why it cannot start.</summary>
        public static bool Start(eRealm realm, string starter, out string reason)
        {
            long now = GameLoop.GameLoopTime;
            string name = DragonName(realm);
            ArmyMusterPoints.Site muster = ArmyMusterPoints.DragonMusterSite(realm);
            ArmyMusterPoints.Site front = ArmyMusterPoints.DragonFrontSite(realm);
            ArmyMusterPoints.Site inner = ArmyMusterPoints.DragonInnerSite(realm);
            if (name == null || muster == null || front == null || inner == null)
            {
                reason = "Only a realm can call a dragon raid.";
                return false;
            }
            GameNPC dragon = FindDragon(realm);
            if (dragon == null)
            {
                reason = $"{name} is not in its lair. No raid can be called now.";
                return false;
            }
            lock (Sync)
            {
                if (_state != null)
                {
                    reason = $"A dragon raid is already under way: {_state.Dragon?.Name}, {_state.Phase}.";
                    return false;
                }
            }
            if (!RaidSlot.TryBegin(eRaidKind.Dragon, realm, out reason))
                return false;
            string raidId = $"dragon-{GlobalConstants.RealmToName(realm).ToLowerInvariant()}-{now}";
            int target = Math.Max(1, RaidProperties.DRAGON_RAID_ATTACKERS);
            Vector3 musterAt = ArmyMusterPoints.Position(muster);
            var plan = AutonomousBotGroupCoordinator.PlanRaidRecruitment(realm, muster.Region, musterAt, target);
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
            string targetId = $"raid-dragon-{GlobalConstants.RealmToName(realm).ToLowerInvariant()}";
            Point3D lair = DragonLairPlacement.Home(realm);
            var objective = new AutonomousRvrEventLayer.LiveObjective(targetId, dragon.Name, AutonomousRvrEventLayer.Intent.Roam,
                eRealm.None, dragon.CurrentRegionID, lair.X, lair.Y, lair.Z, false, 0, 0, 0, 0);
            Vector3 frontAt = ArmyMusterPoints.Position(front);
            long frontHold = Math.Max(0, RaidProperties.RAID_FRONT_BUFF_SECONDS) * 1000L;
            var marchLeg = new AutonomousRvrEventLayer.RaidLeg(0, AutonomousRvrEventLayer.RaidLegKind.March, front.Name, front.Region,
                (int)frontAt.X, (int)frontAt.Y, (int)frontAt.Z, HoldMilliseconds: frontHold, NoKeepApproach: true,
                ArrivalRadius: AutonomousRvrEventLayer.RaidLegMarkerArrivalRadius);
            if (!AutonomousRvrEventLayer.StartRaidEvent(objective, realm, raidId, AutonomousBotGroupCoordinator.RaidForces(raidId, plan.King),
                    now, out reason, muster, marchLeg))
            {
                foreach (Group group in RaidRoster.GroupsOf(raidId))
                    AutonomousBotGroupCoordinator.ReleaseRaidGroup(group, "The dragon raid could not open its event");
                RaidSlot.Abort();
                return false;
            }
            lock (Sync)
                _state = new State
                {
                    RaidId = raidId, Realm = realm, Dragon = dragon, TargetId = targetId, Front = front, Inner = inner,
                    Phase = Phase.Gather, PhaseSince = now,
                };
            RealmEventNotices.Queue(targetId, realm, $"The call goes out. Our army gathers at {muster.Name}, then hunts {dragon.Name} in its lair!");
            Log($"DRAGON_RAID_STARTED raid={raidId} realm={GlobalConstants.RealmToName(realm)} dragon=\"{dragon.Name}\" starter=\"{starter}\" " +
                $"groups={RaidRoster.GroupsOf(raidId).Length} available={plan.Available} king=\"{plan.King?.Name}\" muster=\"{muster.Name}\" front=\"{front.Name}\"");
            reason = "The call goes out. Your army gathers here.";
            return true;
        }

        /// <summary>Called by the coordinator's pulse outside its lock: phases and the end of the raid.</summary>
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
            GameNPC dragon = state.Dragon;
            if (state.Phase == Phase.Celebrate)
            {
                // Owner 2026-12-19: the engage leg stays on the slain dragon, so every raider stands where it fought
                // (TryEngageRaidBoss, "the target is gone"): the army stays spread out, nobody gathers.
                GameBot[] army = ArmyBots(state.RaidId);
                bool fighting = army.Any(Fights);
                if (CelebrationOver(now - state.PhaseSince, fighting))
                {
                    Log($"DRAGON_RAID_CELEBRATION raid={state.RaidId} state=end seconds={(now - state.PhaseSince) / 1000} stillFighting={fighting}");
                    Finish(state, true, $"Dragon raid succeeded: {dragon?.Name} is slain", now);
                }
                else
                    Celebrate(state, army, now);
                return;
            }
            if (dragon == null || !dragon.IsAlive || dragon.ObjectState != GameObject.eObjectState.Active)
            {
                if (DeathIsSuccess(state.Phase))
                {
                    state.PlayersAtDeath = dragon == null ? [] : PlayersAt(state.Realm, dragon);
                    EnterPhase(state, Phase.Celebrate, now, $"{dragon?.Name} is slain; the army celebrates");
                    Log($"DRAGON_RAID_CELEBRATION raid={state.RaidId} state=start army={ArmyBots(state.RaidId).Count(bot => bot.IsAlive)} alive");
                    return;
                }
                Finish(state, false, $"Dragon raid failed: {dragon?.Name} was slain before the army fought it", now);
                return;
            }
            if (state.ArmySize == 0 && info.Marching)
                state.ArmySize = ArmyBots(state.RaidId).Length;
            bool flying = (dragon.Flags & GameNPC.eFlags.FLYING) != 0;
            bool landed = Landed(flying, dragon.IsWithinRadius(DragonLairPlacement.Home(state.Realm), LairRadius), dragon.InCombat);
            var leg = AutonomousRvrEventLayer.GetRaidLegStatus(state.RaidId, now);
            switch (state.Phase)
            {
                case Phase.Gather:
                    long march = Math.Max(1, RaidProperties.RAID_MARCH_MINUTES) * 60_000L;
                    if (MarchTimedOut(info.MarchTick, leg?.Arrived == true, now, march))
                    {
                        Finish(state, false, $"Dragon raid failed: the army did not reach {dragon.Name}'s lair in time", now);
                        return;
                    }
                    if (leg?.Kind == AutonomousRvrEventLayer.RaidLegKind.March && leg.Arrived)
                    {
                        if (!state.InnerLegSet)
                        {
                            // Owner 2026-12-13: hold at the marker before the lair for the buff pause, then enter.
                            if (leg.HoldUntilTick > now)
                                return;
                            Vector3 innerAt = ArmyMusterPoints.Position(state.Inner);
                            long innerHold = InnerBuffMilliseconds(RaidProperties.RAID_INNER_BUFF_SECONDS);
                            AutonomousRvrEventLayer.SetRaidLeg(state.RaidId, AutonomousRvrEventLayer.RaidLegKind.March,
                                state.Inner.Name, state.Inner.Region, (int)innerAt.X, (int)innerAt.Y, (int)innerAt.Z, now,
                                holdMilliseconds: innerHold, noKeepApproach: true,
                                arrivalRadius: AutonomousRvrEventLayer.RaidLegMarkerArrivalRadius);
                            state.InnerLegSet = true;
                            Log($"DRAGON_RAID_INNER_LEG raid={state.RaidId} place=\"{state.Inner.Name}\" " +
                                $"at={(int)innerAt.X},{(int)innerAt.Y},{(int)innerAt.Z} holdSeconds={innerHold / 1000}");
                            return;
                        }
                        if (leg.HoldUntilTick > now)
                            return;
                        EnterPhase(state, Phase.Wait, now, landed
                            ? "the army is inside the lair"
                            : "the army is inside the lair; the dragon is in the air");
                    }
                    return;
                case Phase.Wait:
                    if (state.ReenterInner)
                    {
                        // Owner 2026-12-13: after a takeoff the army walks back to the marker inside the lair;
                        // the engage waits until the march leader has reached it.
                        if (leg?.Kind != AutonomousRvrEventLayer.RaidLegKind.March || !leg.Arrived)
                            return;
                        state.ReenterInner = false;
                    }
                    if (!landed)
                        return;
                    AutonomousRvrEventLayer.SetRaidEngageLeg(state.RaidId, dragon.Name, dragon, now);
                    // Owner 2026-12-14 (BossFightMode): the casters and healers spread out on the army's side of the dragon,
                    // the side of the marker inside the lair, instead of fighting from the heap they formed there.
                    BossFightMode.AssignPlaces(state.RaidId, dragon, ArmyMusterPoints.Position(state.Inner), ArmyBots(state.RaidId), now);
                    state.WipeSince = 0;
                    state.PositionedLogged = false;
                    EnterPhase(state, Phase.Fight, now, "the dragon is on the ground");
                    RealmEventNotices.Queue(state.TargetId, state.Realm, $"Our army attacks {dragon.Name}!");
                    return;
                case Phase.Fight:
                    if (!state.PositionedLogged && !BossFightMode.StillPositioning(dragon, now))
                    {
                        // Owner 2026-12-15: the army waited for its casters and healers to take their places; this is when it attacks.
                        state.PositionedLogged = true;
                        Log($"DRAGON_RAID_POSITIONED raid={state.RaidId} seconds={(now - state.PhaseSince) / 1000} dragonInCombat={dragon.InCombat}");
                    }
                    if (TookOff(flying, dragon.InCombat))
                    {
                        // Owner 2026-12-13: a takeoff sends the army back to the marker inside the lair,
                        // not to the one outside. Only the first entry pauses: the inner leg carries no hold.
                        Vector3 innerAt = ArmyMusterPoints.Position(state.Inner);
                        if (!AutonomousRvrEventLayer.SetRaidLeg(state.RaidId, AutonomousRvrEventLayer.RaidLegKind.March,
                                state.Inner.Name, state.Inner.Region, (int)innerAt.X, (int)innerAt.Y, (int)innerAt.Z, now,
                                noKeepApproach: true, arrivalRadius: AutonomousRvrEventLayer.RaidLegMarkerArrivalRadius))
                            return;
                        state.ReenterInner = true;
                        BossFightMode.ClearPlaces(ArmyBots(state.RaidId));
                        EnterPhase(state, Phase.Wait, now, "the dragon took off; the army returns inside the lair");
                        return;
                    }
                    if (now - state.PhaseSince < FightGraceMilliseconds)
                        return;
                    int near = ArmyBots(state.RaidId).Count(bot => bot.IsAlive && bot.ObjectState == GameObject.eObjectState.Active &&
                        bot.CurrentRegionID == dragon.CurrentRegionID && bot.IsWithinRadius(dragon, WipeRadius));
                    if (!ArmyWipedOut(near, state.ArmySize))
                    {
                        state.WipeSince = 0;
                        return;
                    }
                    if (state.WipeSince == 0)
                    {
                        state.WipeSince = now;
                        Log($"DRAGON_RAID_ARMY_FALLING raid={state.RaidId} near={near} army={state.ArmySize}");
                        return;
                    }
                    if (now - state.WipeSince >= WipeMilliseconds)
                        Finish(state, false, $"Dragon raid failed: the army fell before {dragon.Name} ({near} of {state.ArmySize} still fighting)", now);
                    return;
            }
        }

        /// <summary>
        /// The loot of the raid's dragon: the raid's bots near it share it (as the old expeditions did); briefly after the end, the
        /// roster that killed it. Null for any other kill.
        /// </summary>
        public static IGameStaticItemOwner LootOwner(GameNPC victim, IEnumerable<GameBot> contributors)
        {
            if (victim == null)
                return null;
            State state;
            FinishedLoot finished;
            lock (Sync)
            {
                state = _state;
                finished = _finished;
            }
            if (state != null && state.Dragon == victim)
            {
                GameBot[] nearby = ArmyBots(state.RaidId).Where(bot => bot.CurrentRegionID == victim.CurrentRegionID &&
                    bot.IsWithinRadius(victim, WorldMgr.VISIBILITY_DISTANCE)).ToArray();
                GamePlayer[] players = PlayersAt(state.Realm, victim);
                return nearby.Length == 0 && players.Length == 0 ? null : new RealmRaidLootOwner(nearby, state.Ledger, players);
            }
            if (finished != null && finished.Dragon == victim && finished.Expires > GameLoop.GameLoopTime &&
                contributors != null && contributors.Any(bot => finished.Members.Contains(bot)))
                return new RealmRaidLootOwner(finished.Members, finished.Ledger, finished.Players);
            return null;
        }

        /// <summary>
        /// Owner 2026-12-19 ("dividere i drop del drago tra i giocatori presenti prima che tra i bot", option A): the raid realm's
        /// players within visibility range of the dragon, who receive its drops before the bots.
        /// </summary>
        private static GamePlayer[] PlayersAt(eRealm realm, GameObject dragon) =>
            dragon.GetPlayersInRadius((ushort)WorldMgr.VISIBILITY_DISTANCE)
                .Where(player => player != null && player.Realm == realm && player.ObjectState == GameObject.eObjectState.Active)
                .ToArray();

        /// <summary>A raider still fighting: attacking, or with an enemy on its aggro list.</summary>
        private static bool Fights(GameBot bot) =>
            bot.IsAlive && (bot.IsAttacking || (bot.Brain as DOL.AI.Brain.BotBrain)?.HasAggro == true);

        /// <summary>Owner 2026-12-19: each raider alive and done fighting shows a festive emote now and then.</summary>
        private static void Celebrate(State state, GameBot[] army, long now)
        {
            foreach (GameBot bot in army)
            {
                if (!bot.IsAlive || Fights(bot) || state.NextCheer.TryGetValue(bot, out long next) && now < next)
                    continue;
                if (BotEmotes.Celebrate(bot, Random.Shared.Next(1_000)))
                    state.NextCheer[bot] = now + Random.Shared.Next(CheerMinGapMilliseconds, CheerMaxGapMilliseconds + 1);
            }
        }

        /// <summary>The raid core forgets the raid once its end ran (groups released, slot waiting).</summary>
        public static void Forget(string raidId)
        {
            lock (Sync)
                if (_state?.RaidId == raidId)
                    _state = null;
        }

        private static GameBot[] ArmyBots(string raidId) => RaidRoster.GroupsOf(raidId)
            .SelectMany(group => group.GetMembersInTheGroup().OfType<GameBot>()).Distinct().ToArray();

        private static void EnterPhase(State state, Phase phase, long now, string why)
        {
            state.Phase = phase;
            state.PhaseSince = now;
            Log($"DRAGON_RAID_PHASE raid={state.RaidId} phase={phase} why=\"{why}\"");
        }

        private static bool Finish(State state, bool success, string reason, long now)
        {
            if (success)
            {
                GameBot[] members = ArmyBots(state.RaidId).Where(bot => bot.CurrentRegionID == state.Dragon.CurrentRegionID &&
                    bot.IsWithinRadius(state.Dragon, WorldMgr.VISIBILITY_DISTANCE)).ToArray();
                lock (Sync)
                    _finished = new FinishedLoot(state.Dragon, members, state.PlayersAtDeath, state.Ledger, now + CompletedLootMilliseconds);
            }
            if (!AutonomousRvrEventLayer.EndRaidEvent(state.RaidId, success, reason, now))
                return false;
            BossFightMode.ClearPlaces(ArmyBots(state.RaidId));
            RealmEventNotices.Queue(state.TargetId, state.Realm, success
                ? $"{state.Dragon?.Name} is slain! Our army returns in triumph."
                : $"The dragon raid has failed. {state.Dragon?.Name} still rules its lair.");
            DragonRaidChat.Schedule(state.Dragon?.Name, state.Realm, success);
            Log($"DRAGON_RAID_ENDED raid={state.RaidId} success={success} phase={state.Phase} reason=\"{reason}\"");
            return true;
        }

        private static void Log(string message)
        {
            var log = DOL.Logging.LoggerManager.Create(typeof(DragonRaid));
            if (log.IsInfoEnabled)
                log.Info(message);
        }
    }
}
