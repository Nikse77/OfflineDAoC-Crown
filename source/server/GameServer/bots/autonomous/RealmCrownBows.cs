using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using DOL.AI.Brain;
using DOL.Events;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-12: while a realm's High King (player) or King (bot) is in its own capital, every bot and NPC
    /// within 350 units greets them once, turning to face them: a bow (60%) or a military salute (40%, owner 2026-12-21) for males, a curtsey for females. The greeting is once per subject
    /// and ruler for each entry into the capital; nothing is saved, and a ruler that leaves and returns starts a new
    /// entry. Light by design: one game-loop timer, a ruler that moved is scanned on the next second, a stationary one
    /// every five seconds.
    /// </summary>
    public static class RealmCrownBows
    {
        public const int Radius = 350;
        // Turn towards the ruler for the greeting, then back to the old facing.
        public const int TurnMilliseconds = 4000;

        private const int TimerMilliseconds = 1000;
        private const int ScanMilliseconds = 5000;
        private const int MovingScanMilliseconds = 1000;
        public const int MoveThreshold = 50;

        private sealed class RulerState
        {
            public long Session;
            public bool InCapital;
            public long NextScanTick;
            public bool HasScan;
            public int LastScanX;
            public int LastScanY;
        }

        private sealed class SubjectState
        {
            public readonly Dictionary<string, long> Sessions = new();
        }

        private static readonly ConditionalWeakTable<GameLiving, RulerState> Rulers = new();
        private static readonly ConditionalWeakTable<GameNPC, SubjectState> Subjects = new();
        // The six crown slots (three High Kings, three Kings): a slot that changes or empties ends the old ruler's entry.
        private static readonly GameLiving[] LastRulers = new GameLiving[6];
        private static ECSGameTimer _timer;
        private static long _nextSession;

        [GameServerStartedEvent]
        public static void Start(DOLEvent e, object sender, EventArgs args)
        {
            _timer?.Stop();
            _timer = new ECSGameTimer(null, Tick, TimerMilliseconds);
        }

        [GameServerStoppedEvent]
        public static void Stop(DOLEvent e, object sender, EventArgs args)
        {
            _timer?.Stop();
            _timer = null;
        }

        private static int Tick(ECSGameTimer timer)
        {
            try
            {
                Scan(RealmCrownTracker.Current, GameLoop.GameLoopTime);
            }
            catch (Exception)
            {
                // A bad NPC must never stop the game loop; the next turn tries again.
            }

            return TimerMilliseconds;
        }

        public static void Scan(RealmCrownView view, long now)
        {
            if (view == null)
                return;

            ScanRuler(view.HighKing(eRealm.Albion), eRealm.Albion, now, 0);
            ScanRuler(view.HighKing(eRealm.Midgard), eRealm.Midgard, now, 1);
            ScanRuler(view.HighKing(eRealm.Hibernia), eRealm.Hibernia, now, 2);
            ScanRuler(view.King(eRealm.Albion), eRealm.Albion, now, 3);
            ScanRuler(view.King(eRealm.Midgard), eRealm.Midgard, now, 4);
            ScanRuler(view.King(eRealm.Hibernia), eRealm.Hibernia, now, 5);
        }

        private static void ScanRuler(GameLiving ruler, eRealm realm, long now, int slot)
        {
            GameLiving previous = LastRulers[slot];
            if (!ReferenceEquals(previous, ruler))
            {
                if (previous != null)
                {
                    RulerState old = Rulers.GetOrCreateValue(previous);
                    old.InCapital = false;
                    old.HasScan = false;
                }
                LastRulers[slot] = ruler;
            }

            if (ruler == null)
                return;

            bool inCapital = IsInOwnCapital(ruler.IsAlive, ruler.ObjectState == GameObject.eObjectState.Active,
                ruler.Realm, realm, ruler.CurrentRegionID, ruler.CurrentRegion?.IsCapitalCity == true);

            RulerState state = Rulers.GetOrCreateValue(ruler);
            if (!inCapital)
            {
                state.InCapital = false;
                state.HasScan = false;
                return;
            }

            if (!state.InCapital)
            {
                state.InCapital = true;
                state.Session = Interlocked.Increment(ref _nextSession);
                state.NextScanTick = 0;
                state.HasScan = false;
            }

            bool moved = MovedEnough(state.HasScan, state.LastScanX, state.LastScanY, ruler.X, ruler.Y, MoveThreshold);
            if (!moved && now < state.NextScanTick)
                return;

            state.NextScanTick = now + (moved ? MovingScanMilliseconds : ScanMilliseconds);
            state.HasScan = true;
            state.LastScanX = ruler.X;
            state.LastScanY = ruler.Y;
            string rulerKey = RulerKey(ruler);
            if (rulerKey.Length == 0)
                return;

            List<GameNPC> nearby = ruler.GetNPCsInRadius(Radius);
            for (int i = 0; i < nearby.Count; i++)
            {
                GameNPC npc = nearby[i];
                if (!ShouldBow(npc == ruler, npc.IsAlive, npc.ObjectState == GameObject.eObjectState.Active,
                        npc.InCombat || npc.IsAttacking, npc.IsStealthed,
                        IsControlledPet(npc is GameBot, npc.Brain is IControlledBrain),
                        npc is GameTrainingDummy || npc is DisplayModel))
                    continue;
                if (HasBowed(npc, rulerKey, state.Session))
                    continue;

                npc.TurnTo(ruler, TurnMilliseconds);
                npc.Emote(EmoteFor(npc.Gender, Random.Shared.Next(100)));
            }
        }

        /// <summary>Pure: a ruler counts only in the capital of its own realm.</summary>
        public static bool IsInOwnCapital(bool alive, bool active, eRealm rulerRealm, eRealm crownRealm,
            int regionId, bool isCapitalCity) =>
            alive && active && rulerRealm == crownRealm && isCapitalCity && regionId == CapitalRegionId(crownRealm);

        public static ushort CapitalRegionId(eRealm realm) => realm switch
        {
            eRealm.Albion => 10,
            eRealm.Midgard => 101,
            eRealm.Hibernia => 201,
            _ => 0,
        };

        /// <summary>Owner 2026-12-21: of the subjects that bow, this share (in percent) bows; the rest give the military salute.</summary>
        public const int BowPercent = 60;

        /// <summary>Pure: females curtsey; males and neutral NPCs bow when <paramref name="roll"/> (0-99) is below
        /// <see cref="BowPercent"/>, otherwise they give the military salute.</summary>
        public static eEmote EmoteFor(eGender gender, int roll) =>
            gender == eGender.Female ? eEmote.Curtsey : roll < BowPercent ? eEmote.Bow : eEmote.Military;

        /// <summary>Pure: who greets a ruler.</summary>
        public static bool ShouldBow(bool isRuler, bool alive, bool active, bool inCombat, bool stealthed,
            bool isControlled, bool isDecoration) =>
            !isRuler && alive && active && !inCombat && !stealthed && !isControlled && !isDecoration;

        /// <summary>
        /// Pure: a controlled pet is skipped, but a GameBot is never a pet even though BotBrain implements
        /// <see cref="IControlledBrain"/>.
        /// </summary>
        public static bool IsControlledPet(bool isBot, bool controlledBrain) => !isBot && controlledBrain;

        /// <summary>Pure: the same subject has already greeted this ruler in this entry.</summary>
        public static bool GreetedAlready(bool hasSession, long lastSession, long session) =>
            hasSession && lastSession == session;

        /// <summary>Pure: a ruler that moved more than the threshold since the last scan is scanned again.</summary>
        public static bool MovedEnough(bool hasScan, int lastX, int lastY, int x, int y, int threshold)
        {
            long dx = (long) x - lastX;
            long dy = (long) y - lastY;
            return hasScan && dx * dx + dy * dy > (long) threshold * threshold;
        }

        private static bool HasBowed(GameNPC npc, string rulerKey, long session)
        {
            SubjectState state = Subjects.GetOrCreateValue(npc);
            bool hasSession = state.Sessions.TryGetValue(rulerKey, out long last);
            if (GreetedAlready(hasSession, last, session))
                return true;

            state.Sessions[rulerKey] = session;
            return false;
        }

        /// <summary>A stable key for the pair: a player's InternalID, a bot's DatabaseID (ObjectID is reused).</summary>
        private static string RulerKey(GameLiving ruler) => ruler switch
        {
            GamePlayer player => "P:" + player.InternalID,
            GameBot bot => "B:" + bot.DatabaseID,
            _ => "O:" + ruler.ObjectID,
        };
    }
}
