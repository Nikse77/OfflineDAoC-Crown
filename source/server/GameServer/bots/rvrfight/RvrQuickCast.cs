using System.Runtime.CompilerServices;
using DOL.GS.SkillHandler;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-18: a caster of the RvR fight module uses Quickcast for one thing only, a control spell (mezz, or a root of 99% or more: the bot's crowd control list has no stuns)
    /// that an interruption would otherwise stop (<see cref="RvrFightTactics.UsesQuickCastForControl"/>). Quickcast stays off for
    /// bots in every other case: the spell handler takes it only for the spell this class armed. As for players, the spell
    /// cannot be interrupted, costs twice the power, and Quickcast waits <see cref="QuickCastAbilityHandler.DISABLE_DURATION"/>.
    /// </summary>
    public static class RvrQuickCast
    {
        /// <summary>An armed Quickcast the cast never took is dropped after this.</summary>
        public const long ArmMilliseconds = 2_000;

        private sealed class State { public int SpellId; public long ArmedUntil, ReadyAt; }
        private static readonly ConditionalWeakTable<GameBot, State> States = new();

        /// <summary>The bot has Quickcast and its 30-second wait is over.</summary>
        public static bool IsReady(GameBot bot) =>
            bot != null && bot.HasAbility(Abilities.Quickcast) &&
            (!States.TryGetValue(bot, out State state) || GameLoop.GameLoopTime >= state.ReadyAt);

        /// <summary>The next cast of this spell is quickcast; the 30-second wait starts now, as the spell is on its way.</summary>
        public static void Arm(GameBot bot, Spell spell)
        {
            State state = States.GetOrCreateValue(bot);
            state.SpellId = spell.ID;
            state.ArmedUntil = GameLoop.GameLoopTime + ArmMilliseconds;
            state.ReadyAt = GameLoop.GameLoopTime + QuickCastAbilityHandler.DISABLE_DURATION;
        }

        /// <summary>The cast did not start: nothing is spent.</summary>
        public static void Disarm(GameBot bot)
        {
            if (States.TryGetValue(bot, out State state))
            {
                state.SpellId = 0;
                state.ArmedUntil = 0;
                state.ReadyAt = 0;
            }
        }

        /// <summary>
        /// Asked by the spell handler of a bot's cast: the Quickcast effect when this spell was armed (once), otherwise null.
        /// </summary>
        public static QuickCastECSGameEffect Take(GameBot bot, Spell spell)
        {
            if (bot == null || spell == null || !States.TryGetValue(bot, out State state) || state.SpellId != spell.ID ||
                GameLoop.GameLoopTime >= state.ArmedUntil)
                return null;
            state.SpellId = 0;
            state.ArmedUntil = 0;
            return EffectListService.GetAbilityEffectOnTarget(bot, eEffect.QuickCast) as QuickCastECSGameEffect ??
                   ECSGameEffectFactory.Create(new(bot, QuickCastECSGameEffect.DURATION, 1), static (in i) => new QuickCastECSGameEffect(i));
        }
    }
}
