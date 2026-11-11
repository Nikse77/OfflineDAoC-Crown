using System.Runtime.CompilerServices;
using DOL.AI.Brain;

namespace DOL.GS
{
    public static class CompanionEngagementMode
    {
        public const int DefensiveRadius = 350;

        /// <summary>Owner 2026-11-01: /cpstop, the retreat. For this long the companions follow and engage nothing.</summary>
        public const int RetreatMilliseconds = 15_000;

        /// <summary>True while a retreat ordered at <paramref name="until"/> still runs at <paramref name="now"/>.</summary>
        public static bool RetreatActive(long until, long now) => until > now;

        private sealed class Mode
        {
            public bool Defensive; public GameLiving Pull; public long RetreatUntil;
            public GameBot AssistBot; public GameLiving AssistTarget; public long AssistUntil;
        }

        /// <summary>
        /// Owner 2026-11-11: how long the companion ordered to assist its leader's attack on an enemy character keeps the
        /// right to fight that target even in /defensive (renewed while it does).
        /// </summary>
        public const int AssistMilliseconds = 30_000;

        /// <summary>
        /// The leader attacks an enemy character and nobody of its party fights it: this companion (and its pet) may engage that
        /// target whatever the mode.
        /// </summary>
        public static void ForceAssist(GamePlayer player, GameBot bot, GameLiving target)
        {
            if (player == null || bot == null || target == null) return;
            Mode mode = Modes.GetOrCreateValue(player);
            mode.AssistBot = bot;
            mode.AssistTarget = target;
            mode.AssistUntil = GameLoop.GameLoopTime + AssistMilliseconds;
        }

        /// <summary>Keeps a still-fighting assistant's right to its target going (the same companion on the same target only).</summary>
        public static void RefreshAssist(GamePlayer player, GameBot bot, GameLiving target)
        {
            if (player != null && Modes.TryGetValue(player, out Mode mode) && mode.AssistBot == bot && mode.AssistTarget == target)
                mode.AssistUntil = GameLoop.GameLoopTime + AssistMilliseconds;
        }
        private static readonly ConditionalWeakTable<GamePlayer, Mode> Modes = new();
        public static void Set(GamePlayer player, bool defensive)
        {
            Mode mode = Modes.GetOrCreateValue(player);
            mode.Defensive = defensive;
            mode.Pull = null;
            mode.RetreatUntil = 0;
            mode.AssistBot = null;
            mode.AssistTarget = null;
            mode.AssistUntil = 0;
            CompanionPvpEngagement.Reset(player);
        }

        /// <summary>The retreat of /cpstop: companions follow their leader and take no target until it runs out.</summary>
        public static void Retreat(GamePlayer player)
        {
            if (player == null) return;
            Modes.GetOrCreateValue(player).RetreatUntil = GameLoop.GameLoopTime + RetreatMilliseconds;
            CompanionPvpEngagement.Reset(player);
        }

        /// <summary>The player who leads this companion, or its pet; never an autonomous world bot.</summary>
        public static GamePlayer LeaderOf(GameLiving actor)
        {
            for (int depth = 0; depth < 8 && actor != null; depth++)
            {
                if (actor is GameBot bot)
                {
                    GamePlayer leader = bot.PlayerGroupLeader ?? bot.Owner;
                    return bot.IsTemporaryGroupHelper && !bot.IsAutonomousWorldBot &&
                        leader != null && bot.Group != null && bot.Group == leader.Group ? leader : null;
                }
                actor = (actor as GameNPC)?.Brain is IControlledBrain controlled ? controlled.Owner : null;
            }
            return null;
        }

        public static GamePlayer DefensiveLeader(GameLiving actor)
        {
            GamePlayer leader = LeaderOf(actor);
            return leader != null && Modes.TryGetValue(leader, out Mode mode) && mode.Defensive ? leader : null;
        }

        public static bool Allows(GameLiving actor, GameLiving target)
        {
            GamePlayer leader = LeaderOf(actor);
            if (leader == null || !Modes.TryGetValue(leader, out Mode mode)) return true;
            // Owner 2026-11-01: a retreat (/cpstop) engages nothing until it runs out: the companions only follow.
            if (RetreatActive(mode.RetreatUntil, GameLoop.GameLoopTime)) return false;
            // Owner 2026-11-11: the companion that assists its leader's attack on an enemy character is never held back by /defensive.
            if (mode.AssistBot != null && mode.AssistTarget == target && target?.IsAlive == true &&
                GameLoop.GameLoopTime < mode.AssistUntil && ReferenceEquals(CompanionPvpEngagement.Character(actor), mode.AssistBot))
                return true;
            return !mode.Defensive || target != null && target.CurrentRegionID == leader.CurrentRegionID &&
                (leader.IsWithinRadius(target, DefensiveRadius) || CompanionPvpEngagement.Defending(actor, target) ||
                 CompanionPvpEngagement.FrontierRoamerInRange(leader, target, true));
        }
        public static void RememberPull(GamePlayer player, GameLiving target)
        {
            if (player != null && Modes.TryGetValue(player, out Mode mode) && mode.Defensive) mode.Pull = target;
        }
        public static GameLiving NearbyPull(GameBot bot)
        {
            GamePlayer player = DefensiveLeader(bot);
            if (player == null || !Modes.TryGetValue(player, out Mode mode)) return null;
            GameLiving target = mode.Pull;
            if (target?.IsAlive != true || target.ObjectState != GameObject.eObjectState.Active ||
                target.CurrentRegionID != player.CurrentRegionID)
            {
                mode.Pull = null;
                return null;
            }
            return Allows(bot, target) ? target : null;
        }
    }
}
