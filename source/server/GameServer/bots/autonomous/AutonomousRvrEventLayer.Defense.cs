using System;
using System.Threading;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.AI.Brain;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public static partial class AutonomousRvrEventLayer
    {
        public const long DefenseResponseMilliseconds = 4 * 60 * 60_000L;
        /// <summary>Owner 2026-12-03: a player-started defense that stops damaging the keep/guards ends after 15 minutes,
        /// even if the 4-hour defense window has not expired (for example, after the player logs off).</summary>
        public const long PlayerDefenseInactivityMilliseconds = 15 * 60_000L;
        public const long DefenseQuietMilliseconds = 3 * 60_000L;
        private const int DefenseContactRadius = 2_500;
        private const int ThirdRealmContactRadius = 4_000;
        private const int DefenseContactHeight = 1_500;
        private sealed record Alarm(AbstractGameKeep Keep, GamePlayer Player, long Tick, int ForceSize);

        // Goal 11 (owner 2026-10-07): the response is sized to the force that started the attack - a solo player, a
        // group (player + up to 7), a /raid 40 or a /raid 80 - and the announcement says how big a force was rallied.
        public enum DefenseScale { Small, Standard, Large, Massive }

        public static DefenseScale ScaleOf(int forceSize) => forceSize switch
        {
            > 40 => DefenseScale.Massive,
            > 8 => DefenseScale.Large,
            > 1 => DefenseScale.Standard,
            _ => DefenseScale.Small,
        };

        /// <summary>The player plus everyone in their group or companion raid.</summary>
        public static int ForceSize(GamePlayer player) => Math.Max(1, (int)(player?.Group?.MemberCount ?? 1));

        public static string RallyLine(DefenseScale scale) => scale switch
        {
            DefenseScale.Massive => "A massive defense force has been rallied!",
            DefenseScale.Large => "A large defensive force has been rallied!",
            DefenseScale.Standard => "A defense force has been rallied!",
            _ => "A small defense force has been rallied!",
        };

        // A war horn, once to the attacking player when the defense is first raised and again only when the force grows
        // into a bigger tier; never repeated per hit. Client sound id (cc_sounds.csv). The default follows the defending
        // realm (Albion 220, Midgard 218, Hibernia 219); a positive value forces one fixed sound for every realm.
        [ServerProperties.ServerProperty("autonomous", "player_keep_defense_horn_sound",
            "Client sound id played once to a player whose keep attack raises a realm defense (0 = the defending realm's cue, >0 = fixed override).", 0)]
        public static int DefenseHornSound;

        /// <summary>The defense horn for a keep: the defending realm's cue, unless a positive override is configured. Pure.</summary>
        public static int DefenseHornFor(eRealm defender, int configured)
        {
            if (configured > 0)
                return configured;
            return defender switch
            {
                eRealm.Albion => 220,
                eRealm.Midgard => 218,
                eRealm.Hibernia => 219,
                _ => 0,
            };
        }
        private sealed record ResponseForce(Force Force, GameBot[] Members);
        private sealed record Warning(GamePlayer Player, string Text, long Until, long Next);
        private static readonly ConcurrentDictionary<string, Alarm> DefenseAlarms = new();
        private static readonly ConcurrentDictionary<string, long> KeepCombatPressure = new();
        private static readonly Dictionary<string, Warning> DefenseWarnings = new();
        private static long _nextDefensePulse;

        // Damage callbacks only replace a bounded, per-keep alarm. Recruitment,
        // chat and all population work run in the coordinator service phase.
        public static void ObserveKeepAttack(AbstractGameKeep keep, GameObject source)
        {
            if (!AutonomousRvrKeepPolicy.IsSiegeObjective(keep)) return;
            string id = $"rvr-keep-{keep.KeepID}";
            long now = GameLoop.GameLoopTime;
            if (source != null && source.Realm != eRealm.None && source.Realm != keep.Realm)
            {
                KeepCombatPressure[id] = now;
                ObserveBattlegroundSiege(keep, source.Realm, now, PlayerInstigator(source) != null);
                CompanionRaidSiege.ObserveKeepUnderAttack(keep);
            }
            GamePlayer player = PlayerInstigator(source);
            if (player == null || player.Realm == eRealm.None || player.Realm == keep.Realm) return;
            // Goal 11: the player's raid fights this siege on its own, planned bot siege or not.
            CompanionRaidSiege.RequestAssault(player, keep);
            if (DefenseAlarms.TryGetValue(id, out var previous) && now - previous.Tick < 1000) return;
            DefenseAlarms[id] = new(keep, player, now, ForceSize(player));
        }

        // Battleground keeps have no planned siege event, so a siege "starts" when an enemy realm first damages the keep
        // after it has been quiet for BattlegroundSiegeQuietMilliseconds. Owner 2026-11-01: the siege starting is no
        // longer announced (the message "Albion's forces have laid siege to ... in ..." was unwanted); the take itself
        // is still announced by PlayerMgr.BroadcastCapture, and BG_SIEGE_STARTED stays in the log for diagnosis.
        public const long BattlegroundSiegeQuietMilliseconds = 5 * 60_000L;
        private static readonly Dictionary<(int Keep, eRealm Attacker, eRealm Holder), long> BattlegroundSiegePressure = new();

        // Timed per attacking realm and holder, so a three-realm brawl announces each realm's siege once, not every hit.
        public static bool BattlegroundSiegeIsNew(long previousTick, long now) =>
            previousTick == 0 || now - previousTick >= BattlegroundSiegeQuietMilliseconds;

        private static void ObserveBattlegroundSiege(AbstractGameKeep keep, eRealm attacker, long now, bool playerInvolved)
        {
            if (!BattlegroundBrackets.IsBattlegroundRegion(keep.Region)) return;
            // A stray bot of a realm too small for an assault is no siege (Thidranki, 2026-10-17: nine announced
            // sieges in two hours by one or two bots each, none of which went anywhere). Players always count.
            if (!playerInvolved && AutonomousBattlegroundWave.TooFewForAssault(attacker, BattlegroundBrackets.ForRegion(keep.Region)))
                return;
            bool fresh;
            lock (BattlegroundSiegePressure)
            {
                var key = ((int)keep.KeepID, attacker, keep.Realm);
                fresh = BattlegroundSiegeIsNew(BattlegroundSiegePressure.GetValueOrDefault(key), now);
                BattlegroundSiegePressure[key] = now;
            }
            if (!fresh) return;
            var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
            if (log.IsInfoEnabled) log.Info($"BG_SIEGE_STARTED keep=\"{keep.Name}\" region={keep.Region} attacker={GlobalConstants.RealmToName(attacker)} " +
                $"holder={(keep.Realm == eRealm.None ? "unclaimed" : GlobalConstants.RealmToName(keep.Realm))}");
        }

        /// <summary>When an enemy realm last damaged this keep (0 if never).</summary>
        public static long LastKeepPressure(AbstractGameKeep keep) =>
            keep == null ? 0 : KeepCombatPressure.GetValueOrDefault($"rvr-keep-{keep.KeepID}");

        public static GamePlayer PlayerInstigator(GameObject source)
        {
            for (int depth = 0; source != null && depth < 8; depth++)
            {
                if (source is GamePlayer player) return player;
                source = source switch
                {
                    GameBot bot when !bot.IsAutonomousWorldBot => bot.Owner ?? bot.PlayerGroupLeader,
                    GameSiegeWeapon siege => siege.Owner,
                    GameNPC npc when npc.Brain is IControlledBrain controlled => controlled.Owner,
                    _ => null
                };
            }
            return null;
        }

        public static int ResponseCap(bool defending) => defending ? 240 : 96;

        /// <summary>Bots recruited per realm for a player-started attack; the defending realm answers in strength,
        /// allied and third-realm helpers use whole groups 8/16/24/32 and never exceed the defenders. Owner
        /// 2026-12-03: one group (8) for a solo player, two groups (16) for a party, five (40) for 9-40 and ten (80)
        /// above 40. Never above <see cref="ResponseCap(bool)"/>.</summary>
        public static int ResponseCap(bool defending, DefenseScale scale) => Math.Min(ResponseCap(defending), scale switch
        {
            DefenseScale.Massive => defending ? 80 : 32,
            DefenseScale.Large => defending ? 40 : 24,
            DefenseScale.Standard => defending ? 16 : 16,
            _ => defending ? 8 : 8,
        });
        public static bool CanRedirectDefense(eRealm previousDefender, eRealm nextDefender,
            string previousPlayer, string nextPlayer, long previousPressure, long nextPressure) =>
            previousDefender == nextDefender && previousDefender != eRealm.None &&
            !string.IsNullOrEmpty(previousPlayer) && previousPlayer == nextPlayer && nextPressure > previousPressure;

        // Different defending realms keep independent four-hour commitments.
        private static bool IsLatestDefenseFocus(ActiveEvent active) => !active.DefenseReaction ||
            !Events.Values.Any(next => next.DefenseReaction && next != active &&
                CanRedirectDefense(active.DefenderRealm, next.DefenderRealm, active.PlayerAccount,
                    next.PlayerAccount, active.LastPressureTick, next.LastPressureTick));

        public static bool BeginDefenseResponse(LiveObjective target, eRealm attacker, string playerAccount, long now) =>
            BeginDefenseResponse(target, attacker, playerAccount, now, DefenseScale.Massive);

        public static bool BeginDefenseResponse(LiveObjective target, eRealm attacker, string playerAccount, long now, DefenseScale scale)
        {
            if (target == null || target.IsPortalKeep || target.IsRelicCarrier || target.OwningRealm == eRealm.None ||
                attacker is not (eRealm.Albion or eRealm.Midgard or eRealm.Hibernia) || attacker == target.OwningRealm) return false;
            lock (Sync)
            {
                // A siege the bots planned (owner 2026-10-07): the player is helping it, not starting one. The fight
                // counts as an observed attack, but no player defense, warning or horn.
                if (Events.TryGetValue(target.Id, out var planned) && !planned.DefenseReaction)
                {
                    planned.AttackObserved = true;
                    return false;
                }
                if (!Events.TryGetValue(target.Id, out var active))
                {
                    active = new ActiveEvent { TargetId = target.Id, Target = target, AttackerRealm = attacker,
                        DefenderRealm = target.OwningRealm, RelicKeep = target.IsRelicKeep, CreatedTick = now,
                        ExpiresTick = now + DefenseResponseMilliseconds, BattleStarted = true, DefenseReaction = true,
                        DefenseScale = scale };
                    Events[target.Id] = active;
                    RealmEventRecords.Begin(target.Id, target.Name, target.IsRelicKeep ? "Relic keep" : "Keep",
                        GlobalConstants.RealmToName(attacker), "Player attack: immediate four-hour defense response");
                    RealmEventRecords.Progress(target.Id, "Battle", "Defenders, friendly helpers and third-realm forces converging", 0, 0);
                }
                bool firstAlarm = active.LastPressureTick == 0;
                if (scale > active.DefenseScale) active.DefenseScale = scale; // never shrinks once rallied
                active.AttackObserved = true;
                active.LastPressureTick = now;
                active.PlayerAccount = playerAccount;
                return firstAlarm;
            }
        }

        public static void PulseDefense(long now)
        {
            if (now < _nextDefensePulse) return;
            _nextDefensePulse = now + 5000;
            lock (Sync)
            {
                Expire(now);
                foreach (var pair in DefenseAlarms.ToArray())
                {
                    if (now - pair.Value.Tick > DefenseQuietMilliseconds)
                    {
                        DefenseAlarms.TryRemove(pair.Key, out _);
                        continue;
                    }
                    var alarm = pair.Value;
                    if (alarm.Keep.Realm == alarm.Player.Realm) continue;
                    var keep = alarm.Keep;
                    var target = new LiveObjective(pair.Key, keep.Name, keep.IsRelic ? Intent.AssaultRelicKeep : Intent.AssaultKeep,
                        keep.Realm, keep.Region, keep.X, keep.Y, keep.Z, keep.IsRelic, 0, 0, 0, 0, UnderAttack: true);
                    DefenseScale scale = ScaleOf(alarm.ForceSize);
                    DefenseScale before = Events.TryGetValue(pair.Key, out var existing) && existing.DefenseReaction ? existing.DefenseScale : scale;
                    bool firstAlarm = BeginDefenseResponse(target, alarm.Player.Realm,
                        alarm.Player.Client?.Account?.Name ?? alarm.Player.Name, alarm.Tick, scale);
                    var active = Events.GetValueOrDefault(pair.Key);
                    if (active == null || !active.DefenseReaction)
                    {
                        DefenseAlarms.TryRemove(pair.Key, out _);
                        continue;
                    }
                    bool grew = !firstAlarm && active.DefenseScale > before;
                    if (firstAlarm || grew)
                    {
                        string rally = RallyLine(active.DefenseScale);
                        string text = firstAlarm
                            ? $"Your attack on {alarm.Keep.Name} has raised the alarm! {rally}"
                            : $"{GlobalConstants.RealmToName(alarm.Keep.Realm)} answers your growing army at {alarm.Keep.Name}! {rally}";
                        DefenseWarnings[pair.Key] = new(alarm.Player, text, now + 15_000, now);
                        int horn = DefenseHornFor(alarm.Keep.Realm, DefenseHornSound);
                        if (horn > 0) alarm.Player.Out.SendSoundEffect((ushort)horn, 0, 0, 0, 0, 0);
                        DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer)).Info(
                            $"PLAYER_KEEP_DEFENSE_SIZED event={pair.Key} keep=\"{alarm.Keep.Name}\" force={alarm.ForceSize} scale={active.DefenseScale} " +
                            $"defenders={ResponseCap(true, active.DefenseScale)} helpers={ResponseCap(false, active.DefenseScale)} first={firstAlarm}");
                    }
                    if (firstAlarm)
                    {
                        RealmEventNotices.Queue(pair.Key, active.DefenderRealm, $"{alarm.Keep.Name} is under attack! {RallyLine(active.DefenseScale)} Rally to its defense immediately!");
                        RealmEventNotices.Queue(pair.Key, alarm.Player.Realm, $"Our forces are attacking {alarm.Keep.Name}. Nearby warbands, lend them aid!");
                        if (ResponseCap(false, active.DefenseScale) > 0)
                            RealmEventNotices.Queue(pair.Key, OtherRealm(active), $"Enemy armies are clashing at {alarm.Keep.Name}. Scouts and warbands, seize your opportunity!");
                    }
                }
                // Quiet travel or an attack in another realm does not cancel
                // this defense. Capture or its fixed deadline still ends it.
                foreach (var stale in KeepCombatPressure.Where(p => now - p.Value > DefenseResponseMilliseconds).ToArray())
                    KeepCombatPressure.TryRemove(stale.Key, out _);
                foreach (var pair in DefenseWarnings.ToArray())
                {
                    var warning = pair.Value;
                    if (now >= warning.Until || warning.Player.ObjectState != GameObject.eObjectState.Active)
                    { DefenseWarnings.Remove(pair.Key); continue; }
                    if (now >= warning.Next)
                    {
                        warning.Player.Out.SendMessage(warning.Text, eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                        DefenseWarnings[pair.Key] = warning with { Next = now + 5000 };
                    }
                }
                if (!Events.Values.Any(e => e.BattleStarted)) return;
            }

            // Resolve coordinator IDs BEFORE taking the event lock (the group
            // coordinator consults event state while holding its own lock).
            var forces = AutonomousBotRegistry.Snapshot()
                .Where(b => b.IsAutonomousWorldBot && !b.IsTemporaryGroupHelper && !b.IsPlayerLedGroup &&
                    b.Level == 50 && b.IsAlive && b.ObjectState == GameObject.eObjectState.Active &&
                    AutonomousObjectiveAssignments.Is(b, eAutonomousObjectiveKind.RvR))
                .GroupBy(AutonomousBotGroupCoordinator.RvrForceId)
                .Select(g => new ResponseForce(new Force(g.Key, g.First().Realm, g.First().Group?.MemberCount ?? g.Count(), 50, 0,
                    MemberIds: g.Select(b => b.DatabaseID).ToArray()), g.ToArray())).ToArray();
            // Resolve the coordinator state before the event lock: the coordinator consults event state while holding its own lock.
            var returningToBorderKeep = forces
                .Where(force => force.Members.Any(b => AutonomousBotGroupCoordinator.IsReturningToBorderKeep(b)))
                .Select(force => force.Force.GroupId)
                .ToHashSet(StringComparer.Ordinal);
            lock (Sync)
            {
                // Keep the groups that were assigned even if a later wipe removes them from the event.
                foreach (var active in Events.Values.Where(e => e.BattleStarted))
                {
                    foreach (var pair in active.Defenders) active.DefendersEver[pair.Key] = pair.Value;
                    foreach (var pair in active.ThirdRealm) active.ThirdRealmEver[pair.Key] = pair.Value;
                }
                foreach (var candidate in forces)
                foreach (var active in Events.Values.Where(e => e.BattleStarted && Participants(e, candidate.Force.Realm).ContainsKey(candidate.Force.GroupId)))
                foreach (var bot in candidate.Members)
                {
                    bool sameRegion = bot.CurrentRegionID == active.Target.RegionId;
                    double distanceSquared = sameRegion
                        ? Vector2.DistanceSquared(new(bot.X, bot.Y), new(active.Target.X, active.Target.Y))
                        : double.PositiveInfinity;
                    if (sameRegion && distanceSquared <= 9000 * 9000 && Math.Abs(bot.Z - active.Target.Z) <= 2000)
                        active.Present[bot.DatabaseID] = (candidate.Force.GroupId, bot.Realm, now, bot, new(bot.X, bot.Y, bot.Z), bot.CurrentRegionID);
                    else active.Present.Remove(bot.DatabaseID);
                    bool defender = active.Defenders.ContainsKey(candidate.Force.GroupId);
                    bool third = active.ThirdRealm.ContainsKey(candidate.Force.GroupId);
                    if (!defender && !third) continue;
                    double contactRadius = third ? ThirdRealmContactRadius : DefenseContactRadius;
                    if (!sameRegion || distanceSquared > contactRadius * contactRadius ||
                        Math.Abs(bot.Z - active.Target.Z) > DefenseContactHeight) continue;
                    RecordDefenseContact(active, candidate.Force.GroupId, bot, third, distanceSquared);
                }
                foreach (var active in Events.Values.Where(e => e.BattleStarted && IsLatestDefenseFocus(e))
                             .OrderByDescending(e => e.LastPressureTick).ToArray())
                {
                    int before = active.Attackers.Values.Sum() + active.Defenders.Values.Sum() + active.ThirdRealm.Values.Sum();
                    foreach (var candidate in forces.OrderBy(f => f.Members.Min(b => b.CurrentRegionID == active.Target.RegionId ?
                                 Vector2.DistanceSquared(new(b.X, b.Y), new(active.Target.X, active.Target.Y)) : float.MaxValue)))
                    {
                        Force force = candidate.Force;
                        if (Participants(active, force.Realm).ContainsKey(force.GroupId)) continue;
                        // Owner 2026-11-12: a bot on its own is never called as reinforcement either; only a group formed beforehand.
                        if (!MayJoinEventAsForce(force.MemberCount)) continue;
                        if (ReleasedForces.ContainsKey(force.GroupId) ||
                            CarrierEvents.Values.Any(c => c.Participants.Values.Any(r => r.ContainsKey(force.GroupId)))) continue;
                        if (returningToBorderKeep.Contains(force.GroupId)) continue;
                        if (candidate.Members.Any(b => b.InCombat || b.IsAttacking || b.IsStunned || b.IsMezzed ||
                            (b.Brain as BotBrain)?.HasAggro == true || GameRelic.IsPlayerCarryingRelic(b))) continue;
                        // Missing/dead members may catch up. Only mixed-level,
                        // non-RvR or player-led parties are ineligible.
                        if (candidate.Members.Any(b => b.Group != null && b.Group.GetMembersInTheGroup().Any(m =>
                            m is not GameBot member || member.Level != 50 || member.IsPlayerLedGroup ||
                            !member.IsAutonomousWorldBot || !AutonomousObjectiveAssignments.Is(member, eAutonomousObjectiveKind.RvR)))) continue;
                        var previous = Events.Values.FirstOrDefault(e => Participants(e, force.Realm).ContainsKey(force.GroupId));
                        if (previous != null && (!previous.DefenseReaction || !active.DefenseReaction ||
                            !CanRedirectDefense(previous.DefenderRealm, active.DefenderRealm,
                                previous.PlayerAccount, active.PlayerAccount, previous.LastPressureTick, active.LastPressureTick))) continue;
                        // Owner 2026-12-01: the third realm is a patrol too, but it still joins only when it intervenes,
                        // after the five-minute delay. Before this, every event received its third-realm groups.
                        bool thirdRealm = force.Realm != active.AttackerRealm && force.Realm != active.DefenderRealm;
                        if (thirdRealm && (!active.ThirdRealmIntervenes || !active.BattleStarted ||
                            now - active.BattleStartedTick < RealmEventPolicy.ThirdRealmDelayMilliseconds)) continue;
                        int cap = active.DefenseReaction ? ResponseCap(force.Realm == active.DefenderRealm, active.DefenseScale) : SiegeRealmCap(active, force.Realm);
                        if (!TryJoin(Participants(active, force.Realm), force, cap)) continue;
                        // Owner 2026-12-09: a raid's reinforcement is released by the event's end, not by the raid core (EndReleases).
                        if (active.RaidId != null && force.Realm == active.AttackerRealm)
                            active.RaidReinforcements.Add(force.GroupId);
                        if (previous != null)
                        {
                            Participants(previous, force.Realm).Remove(force.GroupId);
                            previous.Slots.Remove(force.GroupId);
                            foreach (long id in force.MemberIds) previous.Present.Remove(id);
                        }
                        foreach (GameBot bot in candidate.Members)
                            bot.TempProperties.SetProperty("RvrEventForce", force.GroupId);
                    }
                    int assigned = active.Attackers.Values.Sum() + active.Defenders.Values.Sum() + active.ThirdRealm.Values.Sum();
                    if (assigned != before)
                    {
                        string detail = $"Reinforcements converging: attackers={active.Attackers.Values.Sum()}, defenders={active.Defenders.Values.Sum()}, third realm={active.ThirdRealm.Values.Sum()}";
                        RealmEventRecords.Progress(active.TargetId, "Battle", detail, assigned,
                            Attendance(active, active.AttackerRealm, now) + Attendance(active, active.DefenderRealm, now) + Attendance(active, OtherRealm(active), now));
                        DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer)).Info($"RVR_REINFORCEMENTS event={active.TargetId} {detail}");
                    }
                }
            }
        }

        /// <summary>
        /// Owner 2026-12-02: the defense may fight under the keep before it reaches its patrol anchor. Log the first
        /// time each defender/third-realm bot enters the keep area; this answers whether the defense actually arrived.
        /// </summary>
        private static void RecordDefenseContact(ActiveEvent active, string forceId, GameBot bot, bool third,
            double distanceSquared)
        {
            HashSet<long> contacts = third ? active.ThirdRealmContacts : active.DefenderContacts;
            if (!contacts.Add(bot.DatabaseID)) return;
            long now = GameLoop.GameLoopTime;
            if (third)
            {
                if (active.ThirdRealmFirstContactTick == 0) active.ThirdRealmFirstContactTick = now;
            }
            else if (active.DefenderFirstContactTick == 0)
                active.DefenderFirstContactTick = now;
            var log = DOL.Logging.LoggerManager.Create(typeof(AutonomousRvrEventLayer));
            if (log.IsInfoEnabled)
                log.Info($"RVR_DEFENSE_CONTACT target={active.TargetId} force={forceId} bot=\"{bot.Name}\" id={bot.DatabaseID} " +
                         $"realm={GlobalConstants.RealmToName(bot.Realm)} role={(third ? "Third" : "Defender")} " +
                         $"distanceToKeep={Math.Round(Math.Sqrt(distanceSquared))} zGap={bot.Z - active.Target.Z} " +
                         $"inCombat={bot.InCombat} aggro={(bot.Brain as BotBrain)?.HasAggro == true}");
        }
    }
}
