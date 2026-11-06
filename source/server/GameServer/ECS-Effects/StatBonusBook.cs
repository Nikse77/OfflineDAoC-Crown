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

        /// <summary>Applies the bonus unless this spell id already holds it. True when it was applied now.</summary>
        public bool TryApply(int spellId, eProperty property, eBuffBonusCategory category, IPropertyIndexer indexer, int value)
        {
            if (indexer == null) return false;
            lock (_lock)
            {
                if (!_applied.TryAdd((spellId, property, category), value)) return false;
                indexer[property] += value;
                return true;
            }
        }

        /// <summary>Takes the bonus back, unless another live effect of the same spell still holds it. True when it was taken back.</summary>
        public bool TryRelease(int spellId, eProperty property, eBuffBonusCategory category, IPropertyIndexer indexer, Func<bool> anotherLiveEffect)
        {
            if (indexer == null) return false;
            lock (_lock)
            {
                var key = (spellId, property, category);
                if (!_applied.TryGetValue(key, out int value) || anotherLiveEffect()) return false;
                _applied.Remove(key);
                indexer[property] -= value;
                return true;
            }
        }
    }
}
