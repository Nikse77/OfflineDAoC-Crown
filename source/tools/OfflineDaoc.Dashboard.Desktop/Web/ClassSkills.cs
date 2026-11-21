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

    internal sealed record LevelEntry(int Level, string Description);

    internal sealed record EffectEntry(string Effect, IReadOnlyList<LevelEntry> Levels);

    internal sealed record LineEntry(string Name, bool IsBase, IReadOnlyList<EffectEntry> Effects);

    internal sealed record SpecEntry(string Name, IReadOnlyList<LineEntry> Lines);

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
        Func<int, SpellRow?> subSpells)
    {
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
                    entries.Add(new LineEntry(line.Name, line.IsBase, effects));
            }
            if (entries.Count > 0)
                result.Add(new SpecEntry(spec.Name, entries));
        }
        return result;
    }
}
