using System.Data.SQLite;
using System.Globalization;

namespace OfflineDaoc.Dashboard.Desktop.Web;

/// <summary>Reads the rows <see cref="ClassSkills"/> needs from the world database (read only).</summary>
internal static class ClassSkillsStore
{
    public static IReadOnlyList<ClassSkills.SpecEntry> Read(string database, int classId)
    {
        using SQLiteConnection connection = Sql.OpenReadOnly(database);

        var specs = new List<ClassSkills.SpecRow>();
        using (SQLiteCommand command = connection.CreateCommand())
        {
            command.CommandText = "SELECT cx.SpecKeyName, COALESCE(sp.Name, cx.SpecKeyName) FROM ClassXSpecialization cx " +
                                  "LEFT JOIN Specialization sp ON sp.KeyName = cx.SpecKeyName WHERE cx.ClassID = @class ORDER BY cx.ClassXSpecializationID";
            command.Parameters.AddWithValue("@class", classId);
            using SQLiteDataReader reader = command.ExecuteReader();
            while (reader.Read())
                specs.Add(new ClassSkills.SpecRow(reader.GetString(0), reader.GetString(1)));
        }
        if (specs.Count == 0)
            return [];

        var lines = new List<ClassSkills.LineRow>();
        using (SQLiteCommand command = connection.CreateCommand())
        {
            command.CommandText = "SELECT SpellLineID, KeyName, Name, Spec, IsBaseLine, ClassIDHint FROM SpellLine";
            using SQLiteDataReader reader = command.ExecuteReader();
            var wanted = specs.Select(spec => spec.KeyName).ToHashSet(StringComparer.Ordinal);
            while (reader.Read())
            {
                string spec = reader.IsDBNull(3) ? string.Empty : reader.GetString(3);
                if (wanted.Contains(spec))
                    lines.Add(new ClassSkills.LineRow(reader.GetInt32(0), reader.GetString(1), reader.GetString(2), spec,
                        Convert.ToInt32(reader.GetValue(4), CultureInfo.InvariantCulture) != 0, reader.IsDBNull(5) ? 0 : reader.GetInt32(5)));
            }
        }

        var spells = new List<ClassSkills.SpellRow>();
        var lineKeys = lines.Select(line => line.KeyName).ToHashSet(StringComparer.Ordinal);
        using (SQLiteCommand command = connection.CreateCommand())
        {
            command.CommandText = "SELECT l.LineName, l.Level, s.SpellID, s.Type, s.Target, s.DamageType, s.SubSpellID, s.Description " +
                                  "FROM LineXSpell l JOIN Spell s ON s.SpellID = l.SpellID";
            using SQLiteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                string line = reader.GetString(0);
                if (lineKeys.Contains(line))
                    spells.Add(Spell(line, reader.GetInt32(1), reader, 2));
            }
        }

        var subs = new Dictionary<int, ClassSkills.SpellRow>();
        foreach (int id in spells.Where(spell => spell.SubSpellId > 0).Select(spell => spell.SubSpellId).Distinct())
        {
            using SQLiteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT '', 0, SpellID, Type, Target, DamageType, SubSpellID, Description FROM Spell WHERE SpellID = @id";
            command.Parameters.AddWithValue("@id", id);
            using SQLiteDataReader reader = command.ExecuteReader();
            if (reader.Read())
                subs[id] = Spell(string.Empty, 0, reader, 2);
        }

        // The styles of the class (owner 2026-11-21: the weapon lines), each with the spells it casts.
        var procs = new Dictionary<int, List<ClassSkills.SpellRow>>();
        using (SQLiteCommand command = connection.CreateCommand())
        {
            command.CommandText = "SELECT sx.StyleID, '', 0, s.SpellID, s.Type, s.Target, s.DamageType, s.SubSpellID, s.Description " +
                                  "FROM StyleXSpell sx JOIN Spell s ON s.SpellID = sx.SpellID JOIN Style st ON st.StyleID = sx.StyleID WHERE st.ClassId = @class";
            command.Parameters.AddWithValue("@class", classId);
            using SQLiteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                int style = reader.GetInt32(0);
                if (!procs.TryGetValue(style, out List<ClassSkills.SpellRow>? list))
                    procs[style] = list = [];
                list.Add(Spell(string.Empty, 0, reader, 3));
            }
        }

        var styles = new List<ClassSkills.StyleRow>();
        using (SQLiteCommand command = connection.CreateCommand())
        {
            command.CommandText = "SELECT StyleID, SpecKeyName, SpecLevelRequirement, StealthRequirement, OpeningRequirementType, OpeningRequirementValue, " +
                                  "AttackResultRequirement, BonusToHit, BonusToDefense FROM Style WHERE ClassId = @class";
            command.Parameters.AddWithValue("@class", classId);
            using SQLiteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                int id = reader.GetInt32(0);
                styles.Add(new ClassSkills.StyleRow(id, Text(reader, 1), Int(reader, 2), Int(reader, 3), Int(reader, 4), Int(reader, 5),
                    Int(reader, 6), Int(reader, 7), Int(reader, 8), procs.TryGetValue(id, out List<ClassSkills.SpellRow>? own) ? own : []));
            }
        }

        return ClassSkills.Build(classId, specs, lines, spells, id => subs.GetValueOrDefault(id), styles);
    }

    private static ClassSkills.SpellRow Spell(string line, int level, SQLiteDataReader reader, int first) =>
        new(line, level, reader.GetInt32(first), Text(reader, first + 1), Text(reader, first + 2),
            reader.IsDBNull(first + 3) ? 0 : Convert.ToInt32(reader.GetValue(first + 3), CultureInfo.InvariantCulture),
            reader.IsDBNull(first + 4) ? 0 : Convert.ToInt32(reader.GetValue(first + 4), CultureInfo.InvariantCulture), Text(reader, first + 5));

    private static int Int(SQLiteDataReader reader, int index) =>
        reader.IsDBNull(index) ? 0 : Convert.ToInt32(reader.GetValue(index), CultureInfo.InvariantCulture);

    private static string Text(SQLiteDataReader reader, int index) => reader.IsDBNull(index) ? string.Empty : reader.GetString(index);
}
