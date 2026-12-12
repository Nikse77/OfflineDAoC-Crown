using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-19: the looks the Bounty Reskin Master offers. They are not read from the item table (the Weapon Reskin Master
    /// does that): they are a fixed list of models, chosen by name (<c>armory_reskin_looks.csv</c>, written
    /// by <c>tools/pet-art/export_armory_reskins.py</c>). A weapon takes the looks of its own kind, whichever hand it is for;
    /// a shield, a helm, a cloak and the five armor pieces take every look of their category. Pure logic, so it can be tested
    /// without a database.
    /// </summary>
    public static class ArmoryReskinCatalog
    {
        public const string Weapon = "weapon";
        public const string Shield = "shield";
        public const string Helm = "helm";
        public const string Cloak = "cloak";
        public const string Torso = "torso";
        public const string Arms = "arms";
        public const string Hands = "hands";
        public const string Legs = "legs";
        public const string Feet = "feet";

        public const string LooksResource = "armory_reskin_looks.csv";

        /// <summary>
        /// Owner 2026-12-12: the owner's own armor sets are not in the embedded list. Armor Set Studio writes them to this file in
        /// the install's data folder (runtime\data, next to the database), and the master reads it again whenever it changes.
        /// </summary>
        public const string OwnerLooksFile = "armor_set_looks.csv";

        /// <summary>The categories the owner's file may give: the five armor pieces and the helm.</summary>
        public static readonly IReadOnlySet<string> OwnerCategories = new HashSet<string> { Torso, Arms, Hands, Legs, Feet, Helm };

        /// <summary>The owner's file: the data folder next to the server folder, where the database is (../data). Pure.</summary>
        public static string OwnerLooksPath(string serverRoot) => Path.GetFullPath(Path.Combine(serverRoot, "..", "data", OwnerLooksFile));

        /// <summary>
        /// The embedded looks and the owner's: a model is offered once, as the embedded list names it; an owner row of another
        /// category than <see cref="OwnerCategories"/> is skipped. Pure.
        /// </summary>
        public static IReadOnlyList<Choice> Merge(IReadOnlyList<Choice> embedded, IEnumerable<Choice> owner)
        {
            var result = new List<Choice>(embedded);
            var models = new HashSet<int>(embedded.Select(choice => choice.Model));
            foreach (Choice choice in owner)
                if (OwnerCategories.Contains(choice.Category) && models.Add(choice.Model))
                    result.Add(choice);
            return result;
        }

        public sealed record Choice(int Model, string Name, string Category);

        /// <summary>The rows (id;name;category) of the list; a header, a blank or a malformed row is skipped.</summary>
        public static IReadOnlyList<Choice> Parse(IEnumerable<string> lines)
        {
            var result = new List<Choice>();
            foreach (string line in lines)
            {
                string[] parts = line.Split(';');
                if (parts.Length >= 3 && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int model) && model > 0 &&
                    !string.IsNullOrWhiteSpace(parts[1]) && !string.IsNullOrWhiteSpace(parts[2]))
                    result.Add(new Choice(model, parts[1].Trim(), parts[2].Trim().ToLowerInvariant()));
            }
            return result;
        }

        /// <summary>
        /// The category of an item the master works on, or null for anything else. A cloak is an item of slot 26, a helm of
        /// slot 21, and torso/arms/hands/legs/feet are their own slots (the item table gives them every armor type and
        /// "magical"); a shield is a shield, a weapon is one of the kinds <see cref="KindOfItem"/> knows.
        /// </summary>
        public static string CategoryOf(int objectType, int itemType, int typeDamage)
        {
            if (objectType == (int)eObjectType.Shield)
                return Shield;
            if (itemType == Slot.CLOAK)
                return Cloak;
            if (itemType == Slot.HELM)
                return Helm;
            if (itemType == Slot.TORSO)
                return Torso;
            if (itemType == Slot.ARMS)
                return Arms;
            if (itemType == Slot.HANDS)
                return Hands;
            if (itemType == Slot.LEGS)
                return Legs;
            if (itemType == Slot.FEET)
                return Feet;
            return KindOfItem(objectType, itemType, typeDamage) != null ? Weapon : null;
        }

        private static string Damage(int typeDamage) => typeDamage switch
        {
            1 => "crush",
            2 => "slash",
            3 => "thrust",
            _ => null,
        };

        private static string WithDamage(string prefix, int typeDamage) => Damage(typeDamage) is { } damage ? prefix + damage : null;

        /// <summary>
        /// The kind of a weapon, the same whatever the realm and the hand (owner 2026-11-19): a one-handed slash weapon (Albion
        /// slashing, Midgard sword, Hibernia blades) takes the looks of all of them, likewise crush (crushing, hammer, blunt) and
        /// thrust (thrust, piercing); the two-handed ones (two-handed, two-handed Midgard sword and hammer, large weapons) are told
        /// apart by damage. An axe is only an axe, and the rest (staffs, bows, spears, scythes...) are their own kinds. A weapon of
        /// no kind the list has looks for gives null.
        /// </summary>
        public static string KindOfItem(int objectType, int itemType, int typeDamage)
        {
            bool twoHanded = itemType == Slot.TWOHAND;
            return (eObjectType)objectType switch
            {
                eObjectType.CrushingWeapon => "crush",
                eObjectType.SlashingWeapon => "slash",
                eObjectType.ThrustWeapon => "thrust",
                eObjectType.TwoHandedWeapon => WithDamage("2h-", typeDamage),
                eObjectType.PolearmWeapon => WithDamage("polearm-", typeDamage),
                eObjectType.Staff => "staff",
                eObjectType.Longbow => "longbow",
                eObjectType.RecurvedBow => "recurve",
                eObjectType.Flexible => WithDamage("flex-", typeDamage),
                eObjectType.Sword => twoHanded ? "2h-slash" : "slash",
                eObjectType.Hammer => twoHanded ? "2h-crush" : "crush",
                eObjectType.Axe or eObjectType.LeftAxe => twoHanded ? "2h-axe" : "axe",
                eObjectType.Spear => WithDamage("spear-", typeDamage),
                eObjectType.HandToHand => WithDamage("h2h-", typeDamage),
                eObjectType.Blades => "slash",
                eObjectType.Blunt => "crush",
                eObjectType.Piercing => "thrust",
                eObjectType.LargeWeapons => WithDamage("2h-", typeDamage),
                eObjectType.CelticSpear => "celtic-spear",
                eObjectType.Scythe => "scythe",
                eObjectType.Instrument => "instrument",
                _ => null,
            };
        }

        // What a look's name says after "<class> Epic ", in the words of the weapon kinds. "DF" only marks the Darkness Falls copy.
        private static readonly Regex EpicName = new(@"^.+? Epic (?<what>.+?)(?:\s*-?\s*DF)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Dictionary<string, string> KindsOfLooks = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Crush"] = "crush", ["Slash"] = "slash", ["Thrust"] = "thrust",
            ["Two Handed Crush"] = "2h-crush", ["Two Handed Slash"] = "2h-slash", ["Two Handed Thrust"] = "2h-thrust",
            ["Polearm Crush"] = "polearm-crush", ["Polearm Slash"] = "polearm-slash",
            ["Staff"] = "staff", ["Longbow"] = "longbow", ["Recurve Bow"] = "recurve",
            ["Flex Crush"] = "flex-crush", ["Flex Slash"] = "flex-slash",
            ["Sword"] = "slash", ["Two Handed Sword"] = "2h-slash",
            ["Hammer"] = "crush", ["Two Handed Hammer"] = "2h-crush",
            ["Axe"] = "axe", ["Two Handed Axe"] = "2h-axe",
            ["Spear Slash"] = "spear-slash", ["Spear Thrust"] = "spear-thrust",
            ["Hand to Hand Crush"] = "h2h-crush", ["Hand to Hand Slash"] = "h2h-slash",
            ["Blade"] = "slash", ["Blunt"] = "crush", ["Pierce"] = "thrust",
            ["Large Blade"] = "2h-slash", ["Large Blunt"] = "2h-crush", ["Large Pierce"] = "2h-thrust",
            ["Celtic Spear"] = "celtic-spear", ["Celtic 2H Spear"] = "celtic-spear",
            ["Scythe"] = "scythe",
            ["Drum"] = "instrument", ["Flute"] = "instrument", ["Harp"] = "instrument", ["Lute"] = "instrument",
        };

        /// <summary>The kind of weapon an "Epic" look is for, from its name, or null when the name says nothing the list knows.</summary>
        public static string KindOfLook(string name)
        {
            Match match = EpicName.Match((name ?? string.Empty).Trim());
            return match.Success && KindsOfLooks.TryGetValue(match.Groups["what"].Value.Trim(), out string kind) ? kind : null;
        }

        /// <summary>
        /// The looks an item can take: those of its category, and for a weapon only those of its kind; never the model it has.
        /// Ordered by name, then model, like the other reskin master.
        /// </summary>
        public static IReadOnlyList<WeaponReskinCatalog.Look> Looks(IEnumerable<Choice> choices, string category, string kind, int currentModel) => choices
            .Where(choice => choice.Category == category && choice.Model != currentModel &&
                             (category != Weapon || (kind != null && KindOfLook(choice.Name) == kind)))
            .GroupBy(choice => choice.Model)
            .Select(group => group.First())
            .Select(choice => new WeaponReskinCatalog.Look(choice.Model, choice.Name, 0))
            .OrderBy(look => look.Name, StringComparer.OrdinalIgnoreCase).ThenBy(look => look.Model)
            .ToList();
    }
}
