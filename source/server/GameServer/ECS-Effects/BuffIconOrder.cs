using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-21: the order of the effect icons, both a group member's icons in the BUFFS window (group_buffs.xml) and
    /// the player's own icons at the top of the screen. First the base buffs and then the spec buffs, always in the same order,
    /// then the other positive effects, then the negative ones; within a rank the effects keep their start order. Pure.
    /// </summary>
    public static class BuffIconOrder
    {
        private static readonly eEffect[] FixedOrder =
        [
            // base buffs
            eEffect.BaseAFBuff, eEffect.StrengthBuff, eEffect.ConstitutionBuff, eEffect.DexterityBuff, eEffect.QuicknessBuff,
            // spec buffs
            eEffect.SpecAFBuff, eEffect.StrengthConBuff, eEffect.DexQuickBuff, eEffect.AcuityBuff,
        ];

        public static readonly int OtherPositiveRank = FixedOrder.Length;
        public static readonly int NegativeRank = FixedOrder.Length + 1;

        /// <summary>The place of an effect: its slot in the fixed order, else other positive, else negative.</summary>
        public static int Rank(eEffect type, bool positive)
        {
            if (!positive) return NegativeRank;
            int index = Array.IndexOf(FixedOrder, type);
            return index >= 0 ? index : OtherPositiveRank;
        }

        /// <summary>The effects in window order; a stable sort, so equal ranks keep the order they came in.</summary>
        public static List<T> Order<T>(IEnumerable<T> effects, Func<T, eEffect> type, Func<T, bool> positive) =>
            effects.OrderBy(effect => Rank(type(effect), positive(effect))).ToList();
    }
}
