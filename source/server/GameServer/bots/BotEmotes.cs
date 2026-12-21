using System;
using System.Runtime.CompilerServices;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-10-27: small human touches for gamebots and companions, animations and the odd line only. A bot answers
    /// a player's emote, dings on a level, bows to whoever raised it, sometimes cheers a realm kill, fidgets while it stands
    /// waiting and waves its party off. Nothing here changes combat, movement or decisions; a bot that is fighting,
    /// casting or stealthed shows nothing.
    /// </summary>
    public static class BotEmotes
    {
        private sealed class State { public long NextEmote, StillSince, NextIdle, IdleAfter; }
        private static readonly ConditionalWeakTable<GameBot, State> States = new();

        public const long MinimumGapMilliseconds = 4_000;
        public const long IdleAfterMilliseconds = 20_000;
        /// <summary>Owner 2026-11-12: each bot waits 20 s plus or minus up to this long, so bots that stopped together do not all fidget together.</summary>
        public const int IdleJitterMilliseconds = 3_000;
        public const int IdleMinimumMilliseconds = 30_000;
        public const int IdleMaximumMilliseconds = 90_000;
        /// <summary>Owner 2026-12-21: four realm kills out of five.</summary>
        public const double VictoryChance = 0.8;
        /// <summary>Owner 2026-12-21: the "ding" line follows every level-up animation.</summary>
        public const double DingLineChance = 1.0;

        private static readonly eEmote[] IdleEmotes = [eEmote.Yawn, eEmote.Drink, eEmote.Ponder, eEmote.Smile];
        private static readonly eEmote[] CelebrationEmotes = [eEmote.Dance, eEmote.Cheer, eEmote.Victory, eEmote.Clap];
        private static readonly string[] DingLines = ["ding!", "Ding!", "ding :)", "finally, ding", "ding! one more"];

        /// <summary>The bot's answer to a player's emote, or null when it lets it pass.</summary>
        public static eEmote? ReplyTo(eEmote emote) => emote switch
        {
            eEmote.Wave => eEmote.Wave,
            eEmote.Bow or eEmote.Curtsey or eEmote.Clap => eEmote.Bow,
            eEmote.Salute or eEmote.Military => eEmote.Salute,
            eEmote.Cheer or eEmote.Victory => eEmote.Cheer,
            eEmote.Hug or eEmote.BlowKiss => eEmote.Blush,
            eEmote.Rude or eEmote.Taunt or eEmote.Slap => eEmote.Shrug,
            eEmote.Dance or eEmote.Laugh or eEmote.Rofl => eEmote.Laugh,
            eEmote.Beckon or eEmote.LetsGo => eEmote.Yes,
            _ => null
        };

        /// <summary>True when a bot standing still since <paramref name="stillSince"/> may fidget now.</summary>
        public static bool ShouldFidget(long now, long stillSince, long nextIdle, long idleAfter = IdleAfterMilliseconds) =>
            now - stillSince >= idleAfter && now >= nextIdle;

        /// <summary>How long this bot must stand still before it fidgets: 17 to 23 seconds, drawn anew for each still period.</summary>
        public static long DrawIdleAfter(Random random) =>
            IdleAfterMilliseconds + random.Next(-IdleJitterMilliseconds, IdleJitterMilliseconds + 1);

        /// <summary>1. A player's emote aimed at the bot: it answers in kind after a moment.</summary>
        public static void Answer(GameBot bot, GamePlayer player, eEmote emote)
        {
            if (bot == null || player == null || bot.Realm != player.Realm || ReplyTo(emote) is not { } reply) return;
            Schedule(bot, Random.Shared.Next(1_000, 2_000), () => Act(bot, reply, player));
        }

        /// <summary>2. A level gained: the level-up animation and a "ding" line.</summary>
        public static void LevelUp(GameBot bot)
        {
            if (bot == null) return;
            Schedule(bot, 1_500, () =>
            {
                if (Act(bot, eEmote.LvlUp, null, allowCombat: true) && Random.Shared.NextDouble() < DingLineChance)
                    bot.Say(DingLines[Random.Shared.Next(DingLines.Length)]);
            });
        }

        /// <summary>3. Raised by someone else: a bow or salute toward them (OnResurrectedBy already says its thanks).</summary>
        public static void Thank(GameBot bot, GameLiving caster)
        {
            if (bot == null || caster == null || caster == bot) return;
            Schedule(bot, 2_500, () =>
            {
                if (!caster.IsAlive || !bot.IsWithinRadius(caster, WorldMgr.ClientVisibilityDistance)) return;
                Act(bot, Random.Shared.Next(2) == 0 ? eEmote.Bow : eEmote.Salute, caster);
            });
        }

        /// <summary>
        /// 4. A realm kill: four times out of five a victory gesture a second or two later, when the bot attacks nobody and no enemy
        /// is on its aggro list. The game counts it in combat for ten seconds after the last blow, so that flag is not
        /// asked here.
        /// </summary>
        public static void Victory(GameBot bot)
        {
            if (bot == null || Random.Shared.NextDouble() >= VictoryChance) return;
            eEmote emote = bot.Realm == eRealm.Midgard && Random.Shared.Next(3) == 0 ? eEmote.BangOnShield
                : Random.Shared.Next(2) == 0 ? eEmote.Victory : eEmote.Cheer;
            Schedule(bot, Random.Shared.Next(1_000, 2_001), () =>
            {
                if (!bot.IsAttacking && (bot.Brain as AI.Brain.BotBrain)?.HasAggro != true)
                    Act(bot, emote, null, allowCombat: true);
            });
        }

        /// <summary>5. Called every think: a bot standing idle for a while fidgets now and then.</summary>
        public static void Tick(GameBot bot)
        {
            if (bot == null) return;
            State state = States.GetOrCreateValue(bot);
            long now = GameLoop.GameLoopTime;
            if (!bot.IsAlive || bot.IsMoving || bot.InCombat || bot.IsAttacking || bot.IsCasting || bot.IsStealthed ||
                bot.IsOnStableMasterRoute)
            {
                state.StillSince = now;
                state.IdleAfter = 0;
                return;
            }
            if (state.StillSince == 0) state.StillSince = now;
            if (state.IdleAfter == 0) state.IdleAfter = DrawIdleAfter(Random.Shared);
            if (!ShouldFidget(now, state.StillSince, state.NextIdle, state.IdleAfter)) return;
            state.NextIdle = now + Random.Shared.Next(IdleMinimumMilliseconds, IdleMaximumMilliseconds + 1);
            Act(bot, IdleEmotes[Random.Shared.Next(IdleEmotes.Length)], null);
        }

        /// <summary>
        /// Owner 2026-12-19 (dragon raid victory, "emote festose e balletti"): a festive emote for the roll; Midgard's bots also
        /// bang on their shields. Pure.
        /// </summary>
        public static eEmote CelebrationEmote(eRealm realm, int roll)
        {
            int count = CelebrationEmotes.Length + (realm == eRealm.Midgard ? 1 : 0);
            int index = Math.Abs(roll % count);
            return index < CelebrationEmotes.Length ? CelebrationEmotes[index] : eEmote.BangOnShield;
        }

        /// <summary>7. A slain raid dragon: a festive emote (the bot fought until a moment ago, so its combat flag is not asked).</summary>
        public static bool Celebrate(GameBot bot, int roll) =>
            bot != null && !bot.IsAttacking && Act(bot, CelebrationEmote(bot.Realm, roll), null, allowCombat: true);

        /// <summary>6. A party sets out from its meeting point: its leader calls it on.</summary>
        public static void SetOut(GameBot leader)
        {
            if (leader == null) return;
            Schedule(leader, 500, () => Act(leader, Random.Shared.Next(2) == 0 ? eEmote.LetsGo : eEmote.Beckon, null));
        }

        private static void Schedule(GameBot bot, int delay, Action action) =>
            _ = new ECSGameTimer(bot, _ =>
            {
                action();
                return 0;
            }, delay);

        private static bool Act(GameBot bot, eEmote emote, GameObject face, bool allowCombat = false)
        {
            if (!bot.IsAlive || bot.ObjectState != GameObject.eObjectState.Active || bot.IsStealthed || bot.IsCasting ||
                !allowCombat && (bot.InCombat || bot.IsAttacking))
                return false;
            State state = States.GetOrCreateValue(bot);
            long now = GameLoop.GameLoopTime;
            lock (state)
            {
                if (now < state.NextEmote) return false;
                state.NextEmote = now + MinimumGapMilliseconds;
            }
            if (face != null && !bot.IsMoving) bot.TurnTo(face);
            bot.Emote(emote);
            return true;
        }
    }
}
