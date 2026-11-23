#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace OfflineDaoc.Dashboard.Desktop.Web;

/// <summary>
/// The spells a class gets, from the world database, for the CLASS SKILLS tab of the web dashboard (owner 2026-11-21): for each of the class's
/// specializations its spell lines, and in each line the effects with the levels they are got at. The lines of a class are the ones the game
/// gives it (<c>Specialization.GetSpellLinesForLiving</c>): the base lines and the spec lines whose class hint is the class, or, when none has
/// it, those with no hint. A base line is got without spending points (its levels are character levels); the levels of a spec line are
/// points in the specialization. A spell is shown by its effect, never by its name. This part has no database in it (tested in
/// UT_ClassSkills); <see cref="ClassSkillsStore"/> reads the rows.
/// </summary>
internal static class ClassSkills
{
    internal sealed record SpecRow(string KeyName, string Name);

    internal sealed record LineRow(int Id, string KeyName, string Name, string Spec, bool IsBase, int ClassHint);

    internal sealed record SpellRow(string Line, int Level, int SpellId, string Type, string Target, int DamageType, int SubSpellId,
        string Description);

    /// <summary>A style of a weapon specialization (<c>Style</c> table).</summary>
    internal sealed record StyleRow(int StyleId, string Spec, int Level, int Stealth, int OpeningType, int OpeningValue, int Result,
        string Name, int Endurance, double Growth, int ToHit, int ToDefense);

    /// <summary>The lines the game gives a class: of the lines of one spec and one kind (base or not), those hinted to the class, else those without hint.</summary>
    public static IReadOnlyList<LineRow> LinesOfClass(int classId, IEnumerable<LineRow> specLines)
    {
        var result = new List<LineRow>();
        foreach (bool isBase in new[] { true, false })
        {
            LineRow[] kind = specLines.Where(line => line.IsBase == isBase).OrderBy(line => line.Id).ToArray();
            LineRow[] hinted = kind.Where(line => line.ClassHint == classId).ToArray();
            result.AddRange(hinted.Length > 0 ? hinted : kind.Where(line => line.ClassHint == 0));
        }
        return result;
    }

    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DexterityQuicknessBuff"] = "Dexterity/Quickness Buff",
        ["DexterityQuicknessDebuff"] = "Dexterity/Quickness Debuff",
        ["StrengthConstitutionBuff"] = "Strength/Constitution Buff",
        ["StrengthConstitutionDebuff"] = "Strength/Constitution Debuff",
        ["BodySpiritEnergyBuff"] = "Body/Spirit/Energy Resist Buff",
        ["HeatColdMatterBuff"] = "Heat/Cold/Matter Resist Buff",
        ["PowerHealthEnduranceRegenBuff"] = "Power/Health/Endurance Regen Buff",
        ["CureNearsightCustom"] = "Cure Nearsight",
        ["Lifedrain"] = "Life Drain",
        ["DamageOverTime"] = "Damage over Time",
        ["HealOverTime"] = "Heal over Time",
        ["ArcheryDoT"] = "Archery Damage over Time",
        ["AFHitsBuff"] = "AF Hits Buff",
    };

    /// <summary>The types whose damage has an element (the damage type of the spell), shown after the effect.</summary>
    private static readonly HashSet<string> Damaging = new(StringComparer.OrdinalIgnoreCase)
    {
        "DirectDamage", "DirectDamageWithDebuff", "Bolt", "DamageOverTime", "Lifedrain", "DamageAdd", "DamageShield", "Archery", "ArcheryDoT",
        "NightshadeNuke", "PiercingMagic", "StyleBleeding",
    };

    // The game's damage types (eDamageType).
    private static readonly Dictionary<int, string> Elements = new()
    {
        [0] = "Natural", [1] = "Crush", [2] = "Slash", [3] = "Thrust", [10] = "Body", [11] = "Cold", [12] = "Energy", [13] = "Heat",
        [14] = "Matter", [15] = "Spirit",
    };

    private static readonly Dictionary<string, string> Targets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Self"] = " (Self)", ["Group"] = " (Grp)", ["Realm"] = " (Realm)", ["Pet"] = " (Pet)", ["Area"] = " (Area)", ["Corpse"] = " (Corpse)",
    };

    /// <summary>"StrengthBuff" becomes "Strength Buff"; the types with a slash or a better name come from a short list.</summary>
    public static string TypeName(string type)
    {
        if (Names.TryGetValue(type, out string? known))
            return known;
        var text = new System.Text.StringBuilder();
        for (int i = 0; i < type.Length; i++)
        {
            if (i > 0 && char.IsUpper(type[i]) && (!char.IsUpper(type[i - 1]) || i + 1 < type.Length && char.IsLower(type[i + 1])))
                text.Append(' ');
            text.Append(type[i]);
        }
        return text.ToString();
    }

    /// <summary>
    /// What a spell does, as the CLASS SKILLS tab shows it: its type (a heal, a strength buff, a bolt...), its element when it is a damage spell
    /// and who it reaches: "Heal (Grp)", "Direct Damage (Cold)", "Offensive Proc (Self): Heal (Grp)". An enemy target adds nothing.
    /// <paramref name="sub"/> is the spell a proc casts.
    /// </summary>
    public static string Effect(SpellRow spell, SpellRow? sub = null)
    {
        string label = TypeName(spell.Type);
        if (Damaging.Contains(spell.Type) && Elements.TryGetValue(spell.DamageType, out string? element))
            label += $" ({element})";
        if (Targets.TryGetValue(spell.Target, out string? target))
            label += target;
        if (sub != null && spell.Type.EndsWith("Proc", StringComparison.OrdinalIgnoreCase))
            label += ": " + Effect(sub);
        return label;
    }

    private static readonly Dictionary<int, string> Results = new()
    {
        [1] = "Miss", [2] = "Hit", [3] = "Parry", [4] = "Block", [5] = "Evade", [6] = "Fumble", [7] = "Style",
    };

    /// <summary>
    /// What a style does, as the tab shows it (never its name): when it can be used (anytime, after one of your own styles, a hit or a miss; after
    /// the enemy's parry, block, evade, miss or fumble; from the back, the side or the front), from stealth
    /// (owner 2026-11-21: no bonuses and no spell effects). "Anytime", "Back", "After enemy Evade", "Back · from stealth".
    /// </summary>
    public static string StyleEffect(StyleRow style)
    {
        string opening = style.OpeningType switch
        {
            2 => style.OpeningValue switch { 0 => "Back", 1 => "Side", 2 => "Front", _ => "Positional" },
            1 => style.Result is 0 ? "After enemy attack" : "After enemy " + Results.GetValueOrDefault(style.Result, "result"),
            _ => style.Result is 0 ? "Anytime" : style.Result is 7 ? "After a style" : "After your " + Results.GetValueOrDefault(style.Result, "result"),
        };
        if (style.OpeningType == 2 && style.Result is not 0)
            opening += ", after " + (style.Result is 7 ? "a style" : "your " + Results.GetValueOrDefault(style.Result, "result"));
        var parts = new List<string> { opening };
        if (style.Stealth > 0) parts.Add("from stealth");
        return string.Join(" · ", parts);
    }

    /// <summary>
    /// The data of a weapon style, for the hint of its level: its name and line, endurance, growth, and its bonuses to
    /// hit and to defense. The tab still shows the styles by when they can be used; the hint carries what the style is.
    /// </summary>
    public static string StyleHint(StyleRow style)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(style.Name) && !string.IsNullOrWhiteSpace(style.Spec))
            parts.Add($"{style.Name} ({style.Spec})");
        else if (!string.IsNullOrWhiteSpace(style.Name))
            parts.Add(style.Name);
        else if (!string.IsNullOrWhiteSpace(style.Spec))
            parts.Add(style.Spec);
        if (style.Endurance > 0)
            parts.Add($"endurance {style.Endurance}");
        if (style.Growth > 0)
            parts.Add($"growth {style.Growth.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)}");
        if (style.ToHit != 0)
            parts.Add($"to hit {style.ToHit:+#;-#;0}");
        if (style.ToDefense != 0)
            parts.Add($"defense {style.ToDefense:+#;-#;0}");
        return string.Join(" · ", parts);
    }

    internal sealed record LevelEntry(int Level, string Description);

    internal sealed record EffectEntry(string Effect, IReadOnlyList<LevelEntry> Levels);

    internal sealed record LineEntry(string Name, bool IsBase, bool IsStyles, IReadOnlyList<EffectEntry> Effects);

    internal sealed record SpecEntry(string Name, IReadOnlyList<LineEntry> Lines);

    /// <summary>A saved bot build, as the bots of a class share it, and how many bots have it.</summary>
    internal sealed record BuildEntry(string Build, int Bots);

    /// <summary>
    /// The saved specs handed by the store (the class's level-50 bots), grouped: the same lines at the same levels
    /// are one build row, with the number of bots that have it. Lines at level 1 are untrained and left out. The list
    /// is the roster's actual builds, not a template catalogue: a build with no bot of that class is not shown.
    /// </summary>
    public static IReadOnlyList<BuildEntry> BuildEntries(IEnumerable<string> serializedSpecs)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string serialized in serializedSpecs)
        {
            string build = FormatBuild(serialized);
            if (build.Length == 0) continue;
            counts[build] = counts.GetValueOrDefault(build) + 1;
        }
        return counts
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => new BuildEntry(pair.Key, pair.Value))
            .ToList();
    }

    private static string FormatBuild(string serialized)
    {
        var lines = new List<(string Line, int Level)>();
        foreach (string part in (serialized ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] pair = part.Split('|');
            if (pair.Length != 2 || !int.TryParse(pair[1], out int level) || level <= 1) continue;
            string line = pair[0].Trim();
            if (line.Length > 0) lines.Add((line, level));
        }
        return string.Join(" · ", lines
            .OrderByDescending(item => item.Level)
            .ThenBy(item => item.Line, StringComparer.OrdinalIgnoreCase)
            .Select(item => $"{item.Line} {item.Level}"));
    }

    /// <summary>
    /// A line's spells grouped by effect, the effect that comes first at the lowest level first (ties by name), each with its levels in order.
    /// <paramref name="subSpells"/> finds the spell a proc casts, by id.
    /// </summary>
    public static IReadOnlyList<EffectEntry> Effects(IEnumerable<SpellRow> spells, Func<int, SpellRow?> subSpells) =>
        spells
            .Select(spell => (Effect: Effect(spell, spell.SubSpellId > 0 ? subSpells(spell.SubSpellId) : null), spell))
            .GroupBy(item => item.Effect)
            .Select(group => new EffectEntry(group.Key, group
                .OrderBy(item => item.spell.Level).ThenBy(item => item.spell.SpellId)
                .Select(item => new LevelEntry(item.spell.Level, item.spell.Description ?? string.Empty)).ToList()))
            .OrderBy(entry => entry.Levels[0].Level).ThenBy(entry => entry.Effect, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>The specializations of a class with their spell lines. A spec with no spell line is left out.</summary>
    public static IReadOnlyList<SpecEntry> Build(int classId, IEnumerable<SpecRow> specs, IEnumerable<LineRow> lines, IEnumerable<SpellRow> spells,
        Func<int, SpellRow?> subSpells, IEnumerable<StyleRow>? styles = null)
    {
        StyleRow[] allStyles = (styles ?? []).ToArray();
        LineRow[] allLines = lines.ToArray();
        SpellRow[] allSpells = spells.ToArray();
        var result = new List<SpecEntry>();
        foreach (SpecRow spec in specs)
        {
            var entries = new List<LineEntry>();
            foreach (LineRow line in LinesOfClass(classId, allLines.Where(item => item.Spec == spec.KeyName)))
            {
                IReadOnlyList<EffectEntry> effects = Effects(allSpells.Where(spell => spell.Line == line.KeyName), subSpells);
                if (effects.Count > 0)
                    entries.Add(new LineEntry(line.Name, line.IsBase, false, effects));
            }
            // The weapon lines (owner 2026-11-21): the styles of the specialization, got at levels of the specialization.
            StyleRow[] ofSpec = allStyles.Where(style => style.Spec == spec.KeyName).ToArray();
            if (ofSpec.Length > 0)
                entries.Add(new LineEntry("Styles", false, true, ofSpec
                    .GroupBy(StyleEffect)
                    .Select(group => new EffectEntry(group.Key, group.OrderBy(style => style.Level).ThenBy(style => style.StyleId)
                        .Select(style => new LevelEntry(style.Level, StyleHint(style))).ToList()))
                    .OrderBy(entry => entry.Levels[0].Level).ThenBy(entry => entry.Effect, StringComparer.OrdinalIgnoreCase)
                    .ToList()));
            if (entries.Count > 0)
                result.Add(new SpecEntry(spec.Name, entries));
        }
        return result;
    }
}
