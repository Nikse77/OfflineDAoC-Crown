using System;
using System.Collections.Generic;
using System.Linq;
using DOL.GS.Spells;

namespace DOL.GS
{
    /// <summary>
    /// The spell families the patched client uses in the SKILLS window. A family is one line's
    /// spells with the same effect, target shape and damage type: the rank names do not matter,
    /// so "Minor Earthen Power", "Earthen Burst" and "Earthen Fury" are one family.
    /// The family number is assigned at send time and need not survive a login.
    /// </summary>
    public static class SpellFamilyTable
    {
        public readonly record struct Entry(ushort InternalId, ushort FamilyId);

        private sealed record Row(SpellLine Line, Spell Spell, string BaseKey);

        public static List<Entry> Build(GamePlayer player)
        {
            var rows = new List<(SpellLine Line, Spell Spell)>();
            if (player == null) return [];

            var seen = new HashSet<int>();
            void Add(SpellLine line, Spell spell)
            {
                if (line == null || spell == null || spell.InternalID <= 0 || !seen.Add(spell.InternalID))
                    return;
                rows.Add((line, spell));
            }

            foreach ((SpellLine line, List<Skill> skills) in player.GetAllUsableListSpells())
            {
                foreach (Skill skill in skills)
                    if (skill is Spell spell) Add(line, spell);
            }

            // Hybrid lines are not in GetAllUsableListSpells.
            foreach ((Skill skill, Skill parent) in player.GetAllUsableSkills())
            {
                if (skill is Spell spell && parent is SpellLine line)
                    Add(line, spell);
            }

            return Build(rows);
        }

        /// <summary>The family entries of the given line/spell pairs, in line and level order.</summary>
        public static List<Entry> Build(IEnumerable<(SpellLine Line, Spell Spell)> spells)
        {
            var rows = spells
                .Where(pair => pair.Line != null && pair.Spell != null && pair.Spell.InternalID > 0)
                .Select(pair => new Row(pair.Line, pair.Spell, BaseKey(pair.Line, pair.Spell)))
                .OrderBy(row => row.Line.ID)
                .ThenBy(row => row.Spell.Level)
                .ThenBy(row => row.Spell.InternalID)
                .ToList();

            var ids = new Dictionary<string, ushort>(StringComparer.Ordinal);
            ushort nextId = 1;
            var result = new List<Entry>(rows.Count);
            foreach (Row row in rows)
            {
                if (!ids.TryGetValue(row.BaseKey, out ushort id))
                {
                    id = nextId++;
                    if (nextId == 0) nextId = 1;
                    ids[row.BaseKey] = id;
                }
                result.Add(new Entry((ushort)row.Spell.InternalID, id));
            }
            return result;
        }

        private static string BaseKey(SpellLine line, Spell spell)
        {
            string type = EffectType(spell.SpellType);
            // Area and single-target ranks are different spells even when the raw target field
            // is the same (area spells keep target Enemy and carry a radius).
            string shape = spell.Radius > 0 ? "area" : "single";
            // The name and the data group are deliberately absent: ranks of one spell can have
            // different names and different SpellGroup values.
            return $"{line.ID}:{line.KeyName}|{type}|{(int)spell.Target}|{(int)spell.DamageType}|{shape}";
        }

        private static string EffectType(eSpellType type) => type switch
        {
            eSpellType.BaseArmorFactorBuff or eSpellType.SpecArmorFactorBuff or eSpellType.PaladinArmorFactorBuff
                => nameof(eSpellType.BaseArmorFactorBuff),
            _ => type.ToString(),
        };
    }
}
