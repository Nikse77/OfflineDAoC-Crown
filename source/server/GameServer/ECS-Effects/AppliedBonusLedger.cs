using System.Collections.Generic;
using DOL.GS.PropertyCalc;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-06: what a stat effect really added to its owner. A sorcerer with two paladins in the group ended with an
    /// endurance regeneration bonus of -270: both chants share one spell id, each pulse of one replaced the effect of the other
    /// as a "renewal" (which is never started), and every end or cancel subtracted a value that had not been added again.
    /// An effect now takes back only what it recorded, once, and a replacing effect takes over the record of the one it replaces.
    /// </summary>
    public sealed class AppliedBonusLedger
    {
        private readonly List<(IPropertyIndexer Indexer, eProperty Property, int Value)> _entries = new();

        private AppliedBonusLedger _supersededBy;

        public bool IsEmpty => _entries.Count == 0;

        /// <summary>True once another effect took over this one's record; it then holds nothing and takes back nothing.</summary>
        public bool IsSuperseded => _supersededBy != null;

        /// <summary>Notes a value already added to the indexer.</summary>
        public void Record(IPropertyIndexer indexer, eProperty property, int value)
        {
            // The start of an effect runs in a queue, after the list already holds its successor: what it applies belongs to the
            // effect that replaced it, which is the one that will take it back.
            if (_supersededBy != null)
            {
                _supersededBy.Record(indexer, property, value);
                return;
            }
            if (indexer != null && value != 0)
                _entries.Add((indexer, property, value));
        }

        /// <summary>Takes back everything recorded, and only once.</summary>
        public void Revert()
        {
            if (_supersededBy != null)
                return;
            foreach ((IPropertyIndexer indexer, eProperty property, int value) in _entries)
                indexer[property] -= value;
            _entries.Clear();
        }

        /// <summary>The record of an effect this one replaces: the bonus stays applied, now owned by this one.</summary>
        public void TakeOver(AppliedBonusLedger other)
        {
            if (other == null || ReferenceEquals(other, this)) return;
            _entries.AddRange(other._entries);
            other._entries.Clear();
            other._supersededBy = this;
        }
    }
}
