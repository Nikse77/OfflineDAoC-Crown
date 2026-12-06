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
    /// population changes only until the next server restart.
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
            int Level, long RealmPoints, DateTime AppointedUtc);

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
                if (Crowns.Values.Any(crown => crown.King == null))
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
            foreach (eRealm realm in Realms)
            {
                Crown crown = Crowns[realm];
                if (crown.HighKing != null && crown.HighKing.ObjectState != GameObject.eObjectState.Active)
                {
                    crown.HighKing = null;
                    crown.HighKingAppointedUtc = default;
                    crown.HighKingVacantLogged = false;
                }

                if (crown.HighKing != null)
                    continue;

                GamePlayer best = BestPlayer(realm, null);
                if (best != null)
                    CrownHighKing(crown, best, "login");
                else if (!crown.HighKingVacantLogged)
                {
                    LogHighKingVacant(realm, "no-players");
                    crown.HighKingVacantLogged = true;
                }
            }
        }

        private static void EvaluateKingsLocked()
        {
            if (!AutonomousPopulationController.RampFinished)
                return;

            GameBot[] active = AutonomousBotRegistry.Snapshot();
            foreach (eRealm realm in Realms)
            {
                Crown crown = Crowns[realm];
                if (!crown.RampSeen)
                {
                    crown.RampSeen = true;
                    crown.KingVacantLogged = false;
                }

                List<(GameBot Bot, RealmCrownPolicy.Candidate Candidate)> candidates = active
                    .Where(bot => bot != null && bot.ObjectState == GameObject.eObjectState.Active &&
                                  bot.Realm == realm && bot.IsAutonomousWorldBot && !bot.IsTemporaryGroupHelper)
                    .Select(bot => (bot, new RealmCrownPolicy.Candidate(realm, bot.Name, bot.Level, bot.AutonomousRealmPoints)))
                    .ToList();

                if (crown.King != null && !candidates.Any(entry => entry.Bot == crown.King))
                {
                    crown.King = null;
                    crown.KingAppointedUtc = default;
                    crown.KingSignature = string.Empty;
                    crown.KingVacantLogged = false;
                }

                if (crown.King == null)
                {
                    (GameBot Bot, RealmCrownPolicy.Candidate Candidate)? best = BestCandidate(candidates);
                    if (best.HasValue)
                        CrownKing(crown, best.Value.Bot, crown.KingEverAppointed ? "removed" : "ramp-end");
                    else if (!crown.KingVacantLogged)
                    {
                        LogKingVacant(realm, "no-active-bots");
                        crown.KingVacantLogged = true;
                    }
                    continue;
                }

                string signature = KingSignature(crown.King);
                if (string.Equals(signature, crown.KingSignature, StringComparison.Ordinal))
                    continue;

                crown.KingSignature = signature;
                (GameBot Bot, RealmCrownPolicy.Candidate Candidate)? challenger = BestCandidate(candidates);
                if (challenger.HasValue && !ReferenceEquals(challenger.Value.Bot, crown.King))
                    CrownKing(crown, challenger.Value.Bot, "objective-change");
            }
        }

        private static (GameBot Bot, RealmCrownPolicy.Candidate Candidate)? BestCandidate(
            IReadOnlyList<(GameBot Bot, RealmCrownPolicy.Candidate Candidate)> candidates)
        {
            (GameBot Bot, RealmCrownPolicy.Candidate Candidate)? best = null;
            foreach ((GameBot Bot, RealmCrownPolicy.Candidate Candidate) entry in candidates)
                if (!best.HasValue || RealmCrownPolicy.Compare(entry.Candidate, best.Value.Candidate) < 0)
                    best = entry;
            return best;
        }

        private static GamePlayer BestPlayer(eRealm realm, GamePlayer exclude)
        {
            GamePlayer bestPlayer = null;
            RealmCrownPolicy.Candidate? best = null;
            foreach (GamePlayer player in ClientService.Instance.GetPlayers())
            {
                if (!IsEligiblePlayer(player) || player == exclude || RealmKey(player.Realm) != realm)
                    continue;

                var candidate = new RealmCrownPolicy.Candidate(realm, player.Name, player.Level, player.RealmPoints);
                if (!best.HasValue || RealmCrownPolicy.Compare(candidate, best.Value) < 0)
                {
                    best = candidate;
                    bestPlayer = player;
                }
            }
            return bestPlayer;
        }

        private static bool IsEligiblePlayer(GamePlayer player) =>
            player != null && player.ObjectState == GameObject.eObjectState.Active &&
            IsPlayerRealm(player.Realm) && player.Client?.Account != null &&
            player.Client.Account.PrivLevel == (uint)ePrivLevel.Player;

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
            Log.Info($"REALM_HIGH_KING_CROWNED realm={RealmName(player.Realm)} name=\"{player.Name}\" " +
                     $"level={player.Level} rp={player.RealmPoints} reason={reason}");
        }

        private static void CrownKing(Crown crown, GameBot bot, string reason)
        {
            crown.King = bot;
            crown.KingAppointedUtc = DateTime.UtcNow;
            crown.KingSignature = KingSignature(bot);
            crown.KingEverAppointed = true;
            crown.KingVacantLogged = false;
            Log.Info($"REALM_KING_APPOINTED realm={RealmName(bot.Realm)} name=\"{bot.Name}\" " +
                     $"level={bot.Level} rp={bot.AutonomousRealmPoints} reason={reason}");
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
                if (crown.HighKing == null)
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
                if (crown.HighKing != player)
                    return;

                crown.HighKing = null;
                crown.HighKingAppointedUtc = default;
                crown.HighKingVacantLogged = false;
                GamePlayer successor = BestPlayer(realm, player);
                if (successor != null)
                    CrownHighKing(crown, successor, "logout");
                else
                {
                    LogHighKingVacant(realm, "logout");
                    crown.HighKingVacantLogged = true;
                }
            }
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
                    if (crown.HighKing != null && crown.HighKing.ObjectState == GameObject.eObjectState.Active)
                        rulers.Add(new RulerStatus(RealmName(realm), "High King", crown.HighKing.Name, "Player",
                            crown.HighKing.CharacterClass?.Name ?? string.Empty, crown.HighKing.Level,
                            crown.HighKing.RealmPoints, crown.HighKingAppointedUtc));

                    if (crown.King != null && crown.King.ObjectState == GameObject.eObjectState.Active)
                        rulers.Add(new RulerStatus(RealmName(realm), "King", crown.King.Name, "Bot",
                            crown.King.CharacterClass?.Name ?? string.Empty, crown.King.Level,
                            crown.King.AutonomousRealmPoints, crown.KingAppointedUtc));
                }
                return rulers.ToArray();
            }
        }
    }
}
