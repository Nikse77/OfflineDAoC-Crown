using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DOL.Database;
using DOL.Events;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-06: the High King is a normal player, the King is an autonomous gamebot. Both are
    /// memory-only titles per realm; nothing is written to the database. The tracker survives live
    /// population changes only until the next server restart. Presence follows the session for players
    /// (ClientService in Playing or Linkdead) and registry membership for bots, never the in-world
    /// object state: a region change removes and re-adds an actor without ending its session.
    /// </summary>
    public static class RealmCrownTracker
    {
        private static readonly Logger Log = LoggerManager.Create(typeof(RealmCrownTracker));
        private static readonly object Sync = new();
        private static readonly eRealm[] Realms = [eRealm.Albion, eRealm.Midgard, eRealm.Hibernia];
        private static readonly Dictionary<eRealm, Crown> Crowns = [];
        private static readonly DOLEventHandler PlayerEnteredHandler = OnPlayerEntered;
        private static readonly DOLEventHandler PlayerQuitHandler = OnPlayerQuit;
        private static System.Threading.Timer _timer;
        private static volatile bool _started;
        private static volatile RealmCrownView _view = RealmCrownView.Empty;
        private static bool _handlers;

        private sealed class Crown
        {
            public GamePlayer HighKing;
            public DateTime HighKingAppointedUtc;
            public GameBot King;
            public DateTime KingAppointedUtc;
            public string KingSignature = string.Empty;
            public bool HighKingVacantLogged;
            public bool KingVacantLogged;
            public bool KingEverAppointed;
            public bool RampSeen;
        }

        public sealed record RulerStatus(string Realm, string Role, string Name, string Kind, string ClassName,
            int Level, string ZoneName, long RealmPoints, DateTime AppointedUtc);

        [GameServerStartedEvent]
        public static void Start(DOLEvent e, object sender, EventArgs args)
        {
            lock (Sync)
            {
                Crowns.Clear();
                foreach (eRealm realm in Realms)
                    Crowns[realm] = new Crown();

                _started = true;
                foreach (eRealm realm in Realms)
                {
                    LogHighKingVacant(realm, "startup");
                    LogKingVacant(realm, "ramp-not-finished");
                    Crowns[realm].HighKingVacantLogged = true;
                    Crowns[realm].KingVacantLogged = true;
                }
                PublishLocked();
            }

            if (!_handlers)
            {
                GameEventMgr.AddHandler(GamePlayerEvent.GameEntered, PlayerEnteredHandler);
                GameEventMgr.AddHandler(GamePlayerEvent.Quit, PlayerQuitHandler);
                _handlers = true;
            }

            _timer?.Dispose();
            _timer = new System.Threading.Timer(_ => Tick(), null, 1000, 1000);
        }

        [GameServerStoppedEvent]
        public static void Stop(DOLEvent e, object sender, EventArgs args)
        {
            lock (Sync)
            {
                _started = false;
                _timer?.Dispose();
                _timer = null;
                Crowns.Clear();
                _view = RealmCrownView.Empty;
            }

            if (_handlers)
            {
                GameEventMgr.RemoveHandler(GamePlayerEvent.GameEntered, PlayerEnteredHandler);
                GameEventMgr.RemoveHandler(GamePlayerEvent.Quit, PlayerQuitHandler);
                _handlers = false;
            }
        }

        public static void OnBotRegistered(GameBot bot)
        {
            lock (Sync)
            {
                if (!_started || !AutonomousPopulationController.RampFinished)
                    return;
                if (Crowns.Values.Any(crown => !IsKingRegistered(crown.King)))
                    EvaluateKingsLocked();
            }
        }

        public static void OnBotRemoved(GameBot bot)
        {
            if (bot == null)
                return;
            lock (Sync)
            {
                if (!_started)
                    return;
                if (Crowns.Values.Any(crown => ReferenceEquals(crown.King, bot)))
                    EvaluateKingsLocked();
            }
        }

        public static void OnAssignmentChanged(GameBot bot)
        {
            if (bot == null)
                return;
            lock (Sync)
            {
                if (!_started)
                    return;
                if (Crowns.Values.Any(crown => ReferenceEquals(crown.King, bot)))
                    EvaluateKingsLocked();
            }
        }

        private static void Tick()
        {
            try
            {
                Evaluate();
            }
            catch (Exception exception)
            {
                Log.Warn("Realm crown evaluation failed", exception);
            }
        }

        private static void Evaluate()
        {
            lock (Sync)
            {
                if (!_started)
                    return;
                EvaluateHighKingsLocked();
                EvaluateKingsLocked();
            }
        }

        private static void EvaluateHighKingsLocked()
        {
            // The client session, not ObjectState, says whether the player is still here.
            // A region change removes the player from the world while the client loads and
            // keeps its session in Playing, so the crown must survive that window.
            List<GamePlayer> online = ClientService.Instance.GetPlayers();
            foreach (eRealm realm in Realms)
            {
                Crown crown = Crowns[realm];
                List<GamePlayer> realmOnline = online
                    .Where(player => IsEligiblePlayer(player) && RealmKey(player.Realm) == realm)
                    .ToList();

                if (crown.HighKing != null && !IsHighKingSessionPresent(crown.HighKing))
                {
                    RealmCrownPolicy.Candidate leaving = CandidateOf(crown.HighKing);
                    RealmCrownPolicy.Candidate? elected = RealmCrownPolicy.HighKingOnLogout(
                        leaving, leaving, realmOnline.Select(CandidateOf));
                    GamePlayer successor = PlayerFor(realmOnline, elected);
                    if (successor != null)
                        CrownHighKing(crown, successor, "presence-lost");
                    else
                        VacateHighKing(crown, realm, "presence-lost");
                    continue;
                }

                if (crown.HighKing != null)
                    continue;

                RealmCrownPolicy.Candidate? best = RealmCrownPolicy.BestForRealm(
                    realmOnline.Select(CandidateOf), realm);
                RealmCrownPolicy.Candidate? candidate = RealmCrownPolicy.HighKingOnLogin(null, best);
                GamePlayer electedPlayer = PlayerFor(realmOnline, candidate);
                if (electedPlayer != null)
                    CrownHighKing(crown, electedPlayer, "login");
                else if (!crown.HighKingVacantLogged)
                {
                    LogHighKingVacant(realm, "no-players");
                    crown.HighKingVacantLogged = true;
                }
            }
        }

        private static void EvaluateKingsLocked()
        {
            bool rampFinished = AutonomousPopulationController.RampFinished;
            GameBot[] registered = AutonomousBotRegistry.RegisteredMembers();

            foreach (eRealm realm in Realms)
            {
                Crown crown = Crowns[realm];
                if (rampFinished && !crown.RampSeen)
                {
                    crown.RampSeen = true;
                    crown.KingVacantLogged = false;
                }

                // Registration, not ObjectState, is presence: an intentional MoveTo keeps
                // the bot registered while it is briefly outside the world.
                List<GameBot> candidates = registered
                    .Where(bot => bot != null && bot.Realm == realm && bot.IsAutonomousWorldBot && !bot.IsTemporaryGroupHelper)
                    .ToList();

                RealmCrownPolicy.Candidate? current = crown.King == null ? null : CandidateOf(crown.King);
                RealmCrownPolicy.Candidate? elected;
                string reason;

                if (!rampFinished)
                {
                    elected = RealmCrownPolicy.KingAfterRamp(current, realm, candidates.Select(CandidateOf), false);
                    reason = "ramp-not-finished";
                }
                else if (crown.King != null && !IsKingRegistered(crown.King))
                {
                    elected = RealmCrownPolicy.KingAfterRemoval(current, current, realm, candidates.Select(CandidateOf));
                    reason = "removed";
                }
                else if (crown.King == null)
                {
                    elected = RealmCrownPolicy.KingAfterRamp(null, realm, candidates.Select(CandidateOf), true);
                    reason = crown.KingEverAppointed ? "removed" : "ramp-end";
                }
                else
                {
                    string signature = KingSignature(crown.King);
                    if (string.Equals(signature, crown.KingSignature, StringComparison.Ordinal))
                        continue;

                    crown.KingSignature = signature;
                    elected = RealmCrownPolicy.KingAfterAssignment(realm, candidates.Select(CandidateOf));
                    reason = "objective-change";
                }

                GameBot successor = BotFor(candidates, elected);
                if (successor == null)
                {
                    if (crown.King != null)
                        VacateKing(crown);

                    if (rampFinished && !crown.KingVacantLogged)
                    {
                        LogKingVacant(realm, "no-active-bots");
                        crown.KingVacantLogged = true;
                    }
                    continue;
                }

                if (ReferenceEquals(successor, crown.King))
                {
                    crown.KingSignature = KingSignature(successor);
                    continue;
                }

                CrownKing(crown, successor, reason);
            }
        }

        private static bool IsHighKingSessionPresent(GamePlayer player) =>
            player?.Client is { } client &&
            RealmCrownPolicy.IsSessionPresent(client.ClientState, ReferenceEquals(client.Player, player));

        private static bool IsKingRegistered(GameBot bot) =>
            bot != null && bot.DatabaseID > 0 && AutonomousBotRegistry.Contains(bot.DatabaseID);

        private static RealmCrownPolicy.Candidate CandidateOf(GamePlayer player) =>
            new(RealmKey(player.Realm), player.Name, player.Level, player.RealmPoints);

        private static RealmCrownPolicy.Candidate CandidateOf(GameBot bot) =>
            new(bot.Realm, bot.Name, bot.Level, bot.AutonomousRealmPoints);

        private static GamePlayer PlayerFor(IReadOnlyList<GamePlayer> online, RealmCrownPolicy.Candidate? candidate)
        {
            if (!candidate.HasValue)
                return null;

            foreach (GamePlayer player in online)
                if (RealmCrownPolicy.SameOffice(CandidateOf(player), candidate.Value))
                    return player;
            return null;
        }

        private static GameBot BotFor(IReadOnlyList<GameBot> candidates, RealmCrownPolicy.Candidate? candidate)
        {
            if (!candidate.HasValue)
                return null;

            foreach (GameBot bot in candidates)
                if (RealmCrownPolicy.SameOffice(CandidateOf(bot), candidate.Value))
                    return bot;
            return null;
        }

        private static bool IsEligiblePlayer(GamePlayer player)
        {
            if (player?.Client?.Account == null)
                return false;

            return player.Client.IsPlaying && IsPlayerRealm(player.Realm) &&
                   player.Client.Account.PrivLevel == (uint)ePrivLevel.Player;
        }

        private static bool IsPlayerRealm(eRealm realm) =>
            realm is eRealm.Albion or eRealm.Midgard or eRealm.Hibernia;

        private static eRealm RealmKey(eRealm realm) => realm switch
        {
            eRealm.Midgard => eRealm.Midgard,
            eRealm.Hibernia => eRealm.Hibernia,
            _ => eRealm.Albion,
        };

        private static string RealmName(eRealm realm) => realm switch
        {
            eRealm.Midgard => "Midgard",
            eRealm.Hibernia => "Hibernia",
            _ => "Albion",
        };

        private static string KingSignature(GameBot bot)
        {
            OfflineWorldBotRecord record = bot?.PersistentRecord;
            return record == null
                ? string.Empty
                : $"{record.ObjectiveKind}|{record.ObjectiveAssignmentId}|{record.ObjectivePhase}";
        }

        private static void CrownHighKing(Crown crown, GamePlayer player, string reason)
        {
            crown.HighKing = player;
            crown.HighKingAppointedUtc = DateTime.UtcNow;
            crown.HighKingVacantLogged = false;
            PublishLocked();
            Log.Info($"REALM_HIGH_KING_CROWNED realm={RealmName(player.Realm)} name=\"{player.Name}\" " +
                     $"level={player.Level} rp={player.RealmPoints} reason={reason}");
            BroadcastRealmKingAppearance(RealmKey(player.Realm));
        }

        private static void VacateHighKing(Crown crown, eRealm realm, string reason)
        {
            crown.HighKing = null;
            crown.HighKingAppointedUtc = default;
            crown.HighKingVacantLogged = true;
            PublishLocked();
            LogHighKingVacant(realm, reason);
            BroadcastRealmKingAppearance(realm);
        }

        private static void CrownKing(Crown crown, GameBot bot, string reason)
        {
            GameBot previous = crown.King;
            crown.King = bot;
            crown.KingAppointedUtc = DateTime.UtcNow;
            crown.KingSignature = KingSignature(bot);
            crown.KingEverAppointed = true;
            crown.KingVacantLogged = false;
            PublishLocked();
            Log.Info($"REALM_KING_APPOINTED realm={RealmName(bot.Realm)} name=\"{bot.Name}\" " +
                     $"level={bot.Level} rp={bot.AutonomousRealmPoints} reason={reason}");
            if (previous != null && !ReferenceEquals(previous, bot))
                BroadcastKingAppearance(previous);
            BroadcastKingAppearance(bot);
        }

        private static void VacateKing(Crown crown)
        {
            GameBot previous = crown.King;
            crown.King = null;
            crown.KingAppointedUtc = default;
            crown.KingSignature = string.Empty;
            crown.KingVacantLogged = false;
            PublishLocked();
            if (previous != null)
                BroadcastKingAppearance(previous);
        }

        private static void BroadcastKingAppearance(GameBot bot)
        {
            if (bot == null)
                return;

            NpcService.Instance.Post<GameBot>(static king =>
            {
                if (king != null && king.ObjectState == GameObject.eObjectState.Active)
                    king.BroadcastLivingEquipmentUpdate();
            }, bot);
        }

        private static void BroadcastRealmKingAppearance(eRealm realm)
        {
            if (Crowns.TryGetValue(realm, out Crown crown))
                BroadcastKingAppearance(crown.King);
        }

        /// <summary>Must be called with Sync held. Publishes the immutable view used by equipment packets.</summary>
        private static void PublishLocked() =>
            _view = RealmCrownView.Create(
                KingLocked(eRealm.Albion), KingLocked(eRealm.Midgard), KingLocked(eRealm.Hibernia),
                HighKingLocked(eRealm.Albion), HighKingLocked(eRealm.Midgard), HighKingLocked(eRealm.Hibernia));

        private static GameBot KingLocked(eRealm realm) =>
            Crowns.TryGetValue(realm, out Crown crown) ? crown.King : null;

        private static GamePlayer HighKingLocked(eRealm realm) =>
            Crowns.TryGetValue(realm, out Crown crown) ? crown.HighKing : null;

        private static string CrownZone(GameLiving living)
        {
            string zone = living?.CurrentZone?.Description;
            if (!string.IsNullOrWhiteSpace(zone))
                return zone;

            string region = living?.CurrentRegion?.Description;
            return string.IsNullOrWhiteSpace(region) ? "-" : region;
        }

        private static void LogHighKingVacant(eRealm realm, string reason) =>
            Log.Info($"REALM_HIGH_KING_VACANT realm={RealmName(realm)} reason={reason}");

        private static void LogKingVacant(eRealm realm, string reason) =>
            Log.Info($"REALM_KING_VACANT realm={RealmName(realm)} reason={reason}");

        private static void OnPlayerEntered(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is not GamePlayer player || !IsEligiblePlayer(player))
                return;

            lock (Sync)
            {
                if (!_started)
                    return;

                Crown crown = Crowns[RealmKey(player.Realm)];
                if (ReferenceEquals(crown.HighKing, player))
                    return;

                RealmCrownPolicy.Candidate? current = crown.HighKing == null ? null : CandidateOf(crown.HighKing);
                RealmCrownPolicy.Candidate entrant = CandidateOf(player);
                RealmCrownPolicy.Candidate? elected = RealmCrownPolicy.HighKingOnLogin(current, entrant);
                if (!elected.HasValue || !RealmCrownPolicy.SameOffice(elected.Value, entrant))
                    return;

                if (current.HasValue)
                {
                    // The same office in a new session: keep the appointment date.
                    crown.HighKing = player;
                    PublishLocked();
                    return;
                }

                CrownHighKing(crown, player, "login");
            }
        }

        private static void OnPlayerQuit(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is not GamePlayer player || !IsPlayerRealm(player.Realm))
                return;

            lock (Sync)
            {
                if (!_started)
                    return;

                eRealm realm = RealmKey(player.Realm);
                Crown crown = Crowns[realm];
                if (!ReferenceEquals(crown.HighKing, player))
                    return;

                List<GamePlayer> online = ClientService.Instance.GetPlayers()
                    .Where(candidate => !ReferenceEquals(candidate, player) && IsEligiblePlayer(candidate) &&
                                        RealmKey(candidate.Realm) == realm)
                    .ToList();
                RealmCrownPolicy.Candidate leaving = CandidateOf(player);
                RealmCrownPolicy.Candidate? elected = RealmCrownPolicy.HighKingOnLogout(
                    leaving, leaving, online.Select(CandidateOf));
                GamePlayer successor = PlayerFor(online, elected);
                if (successor != null)
                    CrownHighKing(crown, successor, "logout");
                else
                    VacateHighKing(crown, realm, "logout");
            }
        }

        /// <summary>Thread-safe and lock-free: the latest published crowns, without taking the lock.</summary>
        public static RealmCrownView Current => _view;

        /// <summary>Thread-safe and lock-free: reads the published view exactly once.</summary>
        public static bool IsKing(GameBot bot)
        {
            RealmCrownView view = _view;
            return view.IsKing(bot);
        }

        /// <summary>
        /// Thread-safe and lock-free: the published flag means a High King is in charge. It is not a
        /// live session check; Quit and the one-second timer still clear a linkdead or absent High King
        /// through VacateHighKing or CrownHighKing, which republish this view.
        /// </summary>
        public static bool HasHighKing(eRealm realm)
        {
            RealmCrownView view = _view;
            return view.HasHighKing(realm);
        }

        /// <summary>The current crowns for the live dashboard snapshot; empty offices are omitted.</summary>
        public static RulerStatus[] Snapshot()
        {
            lock (Sync)
            {
                if (!_started || Crowns.Count == 0)
                    return [];

                var rulers = new List<RulerStatus>(6);
                foreach (eRealm realm in Realms)
                {
                    Crown crown = Crowns[realm];
                    if (crown.HighKing != null && IsHighKingSessionPresent(crown.HighKing))
                        rulers.Add(new RulerStatus(RealmName(realm), "High King", crown.HighKing.Name, "Player",
                            crown.HighKing.CharacterClass?.Name ?? string.Empty, crown.HighKing.Level,
                            CrownZone(crown.HighKing), crown.HighKing.RealmPoints, crown.HighKingAppointedUtc));

                    if (crown.King != null && IsKingRegistered(crown.King))
                        rulers.Add(new RulerStatus(RealmName(realm), "King", crown.King.Name, "Bot",
                            crown.King.CharacterClass?.Name ?? string.Empty, crown.King.Level,
                            CrownZone(crown.King), crown.King.AutonomousRealmPoints, crown.KingAppointedUtc));
                }
                return rulers.ToArray();
            }
        }
    }
}
