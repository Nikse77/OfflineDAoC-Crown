using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using DOL.GS.Spells;

namespace DOL.GS
{
    /// <summary>
    /// The spell families the patched client uses in the SKILLS window. A family is one line's
    /// same effect at different levels, so the client can fold its ranks under one name.
    /// The family number is assigned at send time and need not survive a login.
    /// </summary>
    public static class SpellFamilyTable
    {
        public readonly record struct Entry(ushort InternalId, ushort FamilyId);

        private sealed record Row(SpellLine Line, Spell Spell, string BaseKey, string Stem);

        // Rank words that do not change the skill: "Minor Earthen Power" and "Greater Earthen
        // Power" are both Earthen Power. The stem is used only when a data group has repeated
        // stems (the Theurgist's Power/Burst/Fury damage adds); otherwise the data group is
        // the family (Battlesongs, Enchantment Mastery, ...).
        private static readonly string[] RankWords =
        [
            "Minor", "Lesser", "Major", "Greater", "Great", "Superior", "Mighty", "Supreme",
            "Ultimate", "Amplified", "Enhanced", "Exalted", "Blessed", "Pure", "Improved",
            "Strong", "Weak",
        ];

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
                .Select(pair => new Row(pair.Line, pair.Spell, BaseKey(pair.Line, pair.Spell), Stem(pair.Spell.Name)))
                .OrderBy(row => row.Line.ID)
                .ThenBy(row => row.Spell.Level)
                .ThenBy(row => row.Spell.InternalID)
                .ToList();

            var byBase = rows.GroupBy(row => row.BaseKey, StringComparer.Ordinal);
            var familyOf = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (IGrouping<string, Row> group in byBase)
            {
                Row[] items = group.ToArray();
                bool splitByStem = items[0].Spell.SpellType == eSpellType.DamageAdd &&
                    items.GroupBy(row => row.Stem, StringComparer.Ordinal).Any(stem => stem.Count() > 1);
                foreach (Row row in items)
                    familyOf[Key(row)] = splitByStem ? group.Key + "|" + row.Stem : group.Key;
            }

            var ids = new Dictionary<string, ushort>(StringComparer.Ordinal);
            ushort nextId = 1;
            var result = new List<Entry>(rows.Count);
            foreach (Row row in rows)
            {
                string family = familyOf[Key(row)];
                if (!ids.TryGetValue(family, out ushort id))
                {
                    id = nextId++;
                    if (nextId == 0) nextId = 1;
                    ids[family] = id;
                }
                result.Add(new Entry((ushort)row.Spell.InternalID, id));
            }
            return result;

            static string Key(Row row) => $"{row.Line.ID}:{row.Line.KeyName}|{row.Spell.InternalID}";
        }

        private static string BaseKey(SpellLine line, Spell spell)
        {
            string type = EffectType(spell.SpellType);
            string shape = spell.Radius > 0 ? "area" : "single";
            string key = $"{line.ID}:{line.KeyName}|{type}|{(int)spell.Target}|{(int)spell.DamageType}|{shape}";
            // Armor factor buffs are one family per line even when the ranks have different
            // shield names (Ruby/Cobalt/Emerald/Diamond) or a base/spec variant (Enhanced).
            if (type == nameof(eSpellType.BaseArmorFactorBuff))
                return key + "|armor-factor";
            return key + $"|{spell.Group}|{spell.EffectGroup}";
        }

        private static string EffectType(eSpellType type) => type switch
        {
            eSpellType.BaseArmorFactorBuff or eSpellType.SpecArmorFactorBuff or eSpellType.PaladinArmorFactorBuff
                => nameof(eSpellType.BaseArmorFactorBuff),
            _ => type.ToString(),
        };

        private static string Stem(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return string.Empty;
            string text = name.Trim();
            int parenthesis = text.IndexOf('(');
            if (parenthesis > 0) text = text[..parenthesis].Trim();

            bool changed;
            do
            {
                changed = false;
                foreach (string word in RankWords)
                {
                    if (!text.StartsWith(word + " ", StringComparison.OrdinalIgnoreCase)) continue;
                    text = text[(word.Length + 1)..].Trim();
                    changed = true;
                }
            } while (changed);

            text = Regex.Replace(text, @"\s+(I|II|III|IV|V|VI|VII|VIII|IX|X)$", string.Empty,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            return text.ToLowerInvariant();
        }
    }
}
