using System;
using System.Collections.Generic;
using DOL.GS.PropertyCalc;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-06: the stat bonuses a character holds from spell effects, one per spell id and property. Two paladins chanting
    /// the same chant are one effect renewed again and again, whoever casts the pulse: the bonus is applied once, and taken back only
    /// when no live effect with that spell id is left. (Each effect used to add and subtract by itself; the effects a pulse replaced
    /// subtracted what had not been added again, and a sorcerer with two paladins ended at -270 endurance regeneration.)
    /// </summary>
    public sealed class StatBonusBook
    {
        private readonly Dictionary<(int SpellId, eProperty Property, eBuffBonusCategory Category), int> _applied = new();
        private readonly object _lock = new();

        /// <summary>
        /// Applies the bonus, or raises the one this spell id already holds when this value is stronger (the strongest of the casters
        /// counts). True when the bonus changed.
        /// </summary>
        public bool TryApply(int spellId, eProperty property, eBuffBonusCategory category, IPropertyIndexer indexer, int value)
        {
            if (indexer == null) return false;
            lock (_lock)
            {
                var key = (spellId, property, category);
                if (!_applied.TryGetValue(key, out int held))
                {
                    _applied[key] = value;
                    indexer[property] += value;
                    return true;
                }

                if (Math.Abs(value) <= Math.Abs(held)) return false;
                _applied[key] = value;
                indexer[property] += value - held;
                return true;
            }
        }

        /// <summary>
        /// An effect of the spell ended. <paramref name="strongestRemaining"/> gives the value of the strongest live effect of the same
        /// spell that is left, or null when there is none: the bonus is then taken back, otherwise it settles on that value.
        /// True when the bonus changed.
        /// </summary>
        public bool TryRelease(int spellId, eProperty property, eBuffBonusCategory category, IPropertyIndexer indexer, Func<int?> strongestRemaining)
        {
            if (indexer == null) return false;
            lock (_lock)
            {
                var key = (spellId, property, category);
                if (!_applied.TryGetValue(key, out int held)) return false;

                int? remaining = strongestRemaining();
                if (remaining == null)
                {
                    _applied.Remove(key);
                    indexer[property] -= held;
                    return true;
                }

                if (remaining.Value == held) return false;
                _applied[key] = remaining.Value;
                indexer[property] += remaining.Value - held;
                return true;
            }
        }
    }
}
