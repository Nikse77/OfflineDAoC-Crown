using System;
using System.Collections.Generic;

namespace DOL.GS
{
    /// <summary>Which buffs a /buffgroup casts: /buffgroup, /buffgroup base, /buffgroup spec.</summary>
    public enum eGroupBuffSet
    {
        All,
        Base,
        Spec
    }

    /// <summary>
    /// What /buffgroup casts and in which order (owner 2026-12-22): the four spec buffs Dexterity/Quickness, Strength/Constitution, Acuity
    /// and spec AF, and the four base buffs Constitution, Strength, Dexterity and base AF. Pure rules, no world state.
    /// </summary>
    public static class GroupBuffPlan
    {
        private static readonly eSpellType[] Order =
        [
            eSpellType.DexterityQuicknessBuff, eSpellType.StrengthConstitutionBuff, eSpellType.AcuityBuff,
            eSpellType.ConstitutionBuff, eSpellType.DexterityBuff, eSpellType.StrengthBuff,
            eSpellType.BaseArmorFactorBuff, eSpellType.SpecArmorFactorBuff
        ];

        /// <summary>One of the set's buffs, in the version that can be cast on another member (not a self, pet or pulsing one).</summary>
        public static bool IsGroupBuff(Spell spell, eGroupBuffSet set = eGroupBuffSet.All) =>
            spell != null && spell.Target is eSpellTarget.REALM && !spell.IsPulsing && Array.IndexOf(Order, spell.SpellType) >= 0 &&
            (set is eGroupBuffSet.All || IsSpec(spell.SpellType) == set is eGroupBuffSet.Spec);

        private static bool IsSpec(eSpellType type) =>
            type is eSpellType.DexterityQuicknessBuff or eSpellType.StrengthConstitutionBuff or eSpellType.AcuityBuff or eSpellType.SpecArmorFactorBuff;

        /// <summary>The set of a command's argument (null: none given); false when it is not a known one.</summary>
        public static bool TryParseSet(string argument, out eGroupBuffSet set)
        {
            set = argument?.ToLowerInvariant() switch
            {
                "base" => eGroupBuffSet.Base,
                "spec" => eGroupBuffSet.Spec,
                _ => eGroupBuffSet.All
            };

            return argument == null || set is not eGroupBuffSet.All;
        }

        /// <summary>True when <paramref name="candidate"/> replaces <paramref name="best"/> as the buff to cast of its type.</summary>
        public static bool IsStronger(Spell candidate, Spell best) =>
            best == null || candidate.Value > best.Value || candidate.Value == best.Value && candidate.Level > best.Level;

        /// <summary>The caster's own Dexterity and Dexterity/Quickness first (they shorten the casts that follow), then <see cref="Order"/>.</summary>
        public static int Step(eSpellType type, bool onCaster)
        {
            if (onCaster && type is eSpellType.DexterityBuff)
                return 0;
            if (onCaster && type is eSpellType.DexterityQuicknessBuff)
                return 1;
            return 2 + Array.IndexOf(Order, type);
        }

        /// <summary>The next buff to cast: the lowest step, and within it the first target of the list that needs it.</summary>
        public static bool TryNext<T>(IReadOnlyList<T> targets, T caster, IEnumerable<eSpellType> known, Func<T, eSpellType, bool> needs,
            out T target, out eSpellType type) where T : class
        {
            target = null;
            type = default;
            int best = int.MaxValue;

            foreach (eSpellType candidate in known)
            {
                foreach (T member in targets)
                {
                    int step = Step(candidate, ReferenceEquals(member, caster));

                    if (step >= best || !needs(member, candidate))
                        continue;

                    best = step;
                    target = member;
                    type = candidate;
                }
            }

            return target != null;
        }
    }
}
