using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-19: the lists behind the two model showcase NPCs (Master of Forms: the bodies a mob or an NPC template can
    /// take; Master of Gear: the weapons, shields and armor models an item can take). The client's catalogs are exported once
    /// into two files embedded in GameServer.dll (tools/pet-art/export_model_showcase.py); what the server already uses is read
    /// from the database when a master opens its menu. Pure logic, so it can be tested without a database.
    /// </summary>
    public static class ModelShowcaseCatalog
    {
        public const string BodiesResource = "model_showcase_bodies.csv";
        public const string GearResource = "model_showcase_gear.csv";

        /// <summary>A body of the client's monsters.csv: a model id for Mob.Model or NpcTemplate.Model.</summary>
        public sealed record Body(int Model, string Name, string Nif, bool Female);

        /// <summary>A weapon, shield or armor model of the client's objects.csv: a model id for DbItemTemplate.Model.</summary>
        public sealed record Gear(int Model, string Name, string NifName, int Slot, string Kind);

        /// <summary>What the item table says about a model: how many items use it, in which slot and as which object type.</summary>
        public sealed record GearUsage(int Count, int ItemType, int ObjectType);

        /// <summary>One line of a menu. <see cref="Slot"/> is the inventory slot to show a piece of gear in (0 for a body).</summary>
        public sealed record Entry(int Model, string Name, string Group, int Slot, string Detail, int Used);

        public const int ShieldObjectType = 42;
        public const int ShieldSlot = 11;
        private const int RightHandSlot = 10, LeftHandSlot = 11, TwoHandSlot = 12, RangedSlot = 13;

        /// <summary>The menu group of a piece of gear, from the slot it fills.</summary>
        public static string GroupOfGear(bool shield, int slot) => shield ? "shields" : slot switch
        {
            RightHandSlot or LeftHandSlot or TwoHandSlot => "weapons",
            RangedSlot => "bows",
            21 => "helms",
            22 => "gloves",
            23 => "boots",
            25 => "torsos",
            26 => "cloaks",
            27 => "legs",
            28 => "arms",
            _ => "other",
        };

        /// <summary>The slot name shown in the chat line of a piece of gear.</summary>
        public static string SlotName(bool shield, int slot) => shield ? "shield" : slot switch
        {
            RightHandSlot => "one-handed weapon",
            LeftHandSlot => "left-hand weapon",
            TwoHandSlot => "two-handed weapon",
            RangedSlot => "ranged weapon",
            21 => "helm",
            22 => "gloves",
            23 => "boots",
            25 => "torso armor",
            26 => "cloak",
            27 => "leg armor",
            28 => "arm armor",
            _ => "unknown slot",
        };

        /// <summary>The body files' lines (the header and any line that is not a full row are skipped).</summary>
        public static IReadOnlyList<Body> ParseBodies(IEnumerable<string> lines)
        {
            var result = new List<Body>();
            foreach (string[] parts in Rows(lines, 4))
                if (int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int model) && model > 0)
                    result.Add(new Body(model, Clean(parts[1]), parts[2].Trim(), parts[3].Trim() == "1"));
            return result;
        }

        /// <summary>The gear file's lines (the header and any line that is not a full row are skipped).</summary>
        public static IReadOnlyList<Gear> ParseGear(IEnumerable<string> lines)
        {
            var result = new List<Gear>();
            foreach (string[] parts in Rows(lines, 5))
                if (int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int model) && model > 0 &&
                    int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int slot))
                    result.Add(new Gear(model, Clean(parts[1]), parts[2].Trim(), slot, parts[4].Trim()));
            return result;
        }

        /// <summary>A race with fewer bodies than this is not a group of its own: the group list must fit one popup (2,048 bytes).</summary>
        public const int SmallestBodyGroup = 10;

        /// <summary>The group of the races too small to have their own.</summary>
        public const string OtherBodies = "other";

        /// <summary>
        /// One entry per body, grouped by race (the first word of its name; the races with fewer than
        /// <see cref="SmallestBodyGroup"/> bodies share <see cref="OtherBodies"/>), each with the number of mobs and templates
        /// that use it. Entries are ordered by group, then name, then model.
        /// </summary>
        public static IReadOnlyList<Entry> BodyEntries(IEnumerable<Body> bodies, IReadOnlyDictionary<int, int> usedBy)
        {
            List<Body> all = bodies.ToList();
            var size = all.GroupBy(body => GroupOfBody(body.Name)).ToDictionary(group => group.Key, group => group.Count());
            return all
                .Select(body =>
                {
                    string race = GroupOfBody(body.Name);
                    return new Entry(body.Model, body.Name, size[race] < SmallestBodyGroup ? OtherBodies : race, 0,
                        $"NIF {body.Nif}{(body.Female ? ", female" : "")}", usedBy.TryGetValue(body.Model, out int used) ? used : 0);
                })
                .OrderBy(entry => entry.Group, StringComparer.Ordinal).ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(entry => entry.Model)
                .ToList();
        }

        /// <summary>
        /// One entry per piece of gear. A model some item already uses takes its slot and its shield or not from the item table
        /// (the real values); any other keeps the exporter's guess.
        /// </summary>
        public static IReadOnlyList<Entry> GearEntries(IEnumerable<Gear> gear, IReadOnlyDictionary<int, GearUsage> usage) => gear
            .Select(piece =>
            {
                usage.TryGetValue(piece.Model, out GearUsage used);
                bool shield = used?.ObjectType == ShieldObjectType || used == null && piece.Kind == "shield";
                int slot = shield ? ShieldSlot : used != null && used.ItemType > 0 ? used.ItemType : piece.Slot;
                return new Entry(piece.Model, piece.Name, GroupOfGear(shield, slot), slot,
                    $"{SlotName(shield, slot)}, NIF {piece.NifName}{(used == null ? ", slot guessed" : "")}", used?.Count ?? 0);
            })
            .OrderBy(entry => entry.Group, StringComparer.Ordinal).ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Model)
            .ToList();

        /// <summary>The race a body belongs to: the first word of its name, lower case.</summary>
        public static string GroupOfBody(string name)
        {
            string trimmed = (name ?? string.Empty).Trim();
            int space = trimmed.IndexOf(' ');
            return (space < 0 ? trimmed : trimmed[..space]).ToLowerInvariant();
        }

        /// <summary>The groups of a list with their sizes, ordered by name.</summary>
        public static IReadOnlyList<(string Group, int Count, int Unused)> Groups(IEnumerable<Entry> entries) => entries
            .GroupBy(entry => entry.Group)
            .Select(group => (group.Key, group.Count(), group.Count(entry => entry.Used == 0)))
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .ToList();

        /// <summary>
        /// The entries of one group (all when <paramref name="group"/> is empty), left out the ones some mob or item uses when
        /// <paramref name="unusedOnly"/>, and only those whose name has <paramref name="find"/> in it when it is given.
        /// </summary>
        public static IReadOnlyList<Entry> Filter(IEnumerable<Entry> entries, string group, bool unusedOnly, string find) => entries
            .Where(entry => string.IsNullOrEmpty(group) || entry.Group == group)
            .Where(entry => !unusedOnly || entry.Used == 0)
            .Where(entry => string.IsNullOrWhiteSpace(find) || entry.Name.Contains(find.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToList();

        /// <summary>
        /// A popup message may not pass 2,048 bytes in one packet (the server discards a bigger one). The lines of a page fill at
        /// most this many characters; header, buttons and the packet's own bytes stay in the remainder.
        /// </summary>
        public const int PageCharacters = 1_500;

        /// <summary>One line of a page: the number the player tells the master, the name and whether anything uses the model.</summary>
        public static string LineOf(int number, Entry entry) =>
            $"[show {number}] {entry.Name} - {(entry.Used == 0 ? "not used" : "used " + entry.Used.ToString(CultureInfo.InvariantCulture))}\n";

        /// <summary>
        /// The entries split into pages, each as many lines as fit in <paramref name="characters"/> (at least one), keeping their
        /// order. An entry keeps its number (counted from 1 over all the pages) on whatever page it falls.
        /// </summary>
        public static IReadOnlyList<IReadOnlyList<(int Number, Entry Entry)>> Pages(IReadOnlyList<Entry> entries, int characters = PageCharacters)
        {
            var pages = new List<IReadOnlyList<(int Number, Entry Entry)>>();
            var page = new List<(int Number, Entry Entry)>();
            int used = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                int length = LineOf(i + 1, entries[i]).Length;
                if (page.Count > 0 && used + length > characters)
                {
                    pages.Add(page);
                    page = new List<(int Number, Entry Entry)>();
                    used = 0;
                }
                page.Add((i + 1, entries[i]));
                used += length;
            }
            if (page.Count > 0 || pages.Count == 0)
                pages.Add(page);
            return pages;
        }

        /// <summary>The lines of an embedded data file, or an empty list if the resource is missing.</summary>
        public static IReadOnlyList<string> ReadResource(string suffix)
        {
            Assembly assembly = typeof(ModelShowcaseCatalog).Assembly;
            string resource = assembly.GetManifestResourceNames().FirstOrDefault(name => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
            if (resource == null)
                return Array.Empty<string>();

            using Stream stream = assembly.GetManifestResourceStream(resource);
            using var reader = new StreamReader(stream, new UTF8Encoding(false));
            var lines = new List<string>();
            while (reader.ReadLine() is { } line)
                lines.Add(line);
            return lines;
        }

        private static IEnumerable<string[]> Rows(IEnumerable<string> lines, int columns)
        {
            foreach (string line in lines)
            {
                string[] parts = line.Split(';');
                if (parts.Length >= columns)
                    yield return parts;
            }
        }

        // A name with [ ] would turn into a chat link.
        private static string Clean(string name) => name.Replace("[", "(").Replace("]", ")").Trim();
    }
}
