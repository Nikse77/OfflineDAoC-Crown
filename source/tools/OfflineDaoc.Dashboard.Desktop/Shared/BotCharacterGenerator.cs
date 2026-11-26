// The usings and the nullable context are written out because the server's test project compiles this file too (it has no
// implicit usings): the class choice is tested there (UT_BotCharacterGenerator).
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace OfflineDaoc.Launcher;

internal static class BotCharacterGenerator
{
    internal sealed record Identity(string Name, int Realm, int Gender, int ClassId, string ClassName, int RaceId, string RaceName);
    private sealed record Choice(int ClassId, string ClassName, params (int Id, string Name)[] Races);

    private static readonly IReadOnlyDictionary<int, Choice[]> Choices = new Dictionary<int, Choice[]>
    {
        [1] =
        [
            new(1, "Paladin", (2, "Avalonian"), (1, "Briton"), (3, "Highlander"), (4, "Saracen")),
            new(2, "Armsman", (2, "Avalonian"), (1, "Briton"), (3, "Highlander"), (13, "Inconnu"), (4, "Saracen")),
            new(3, "Scout", (1, "Briton"), (3, "Highlander"), (13, "Inconnu"), (4, "Saracen")),
            new(4, "Minstrel", (1, "Briton"), (3, "Highlander"), (4, "Saracen")),
            new(5, "Theurgist", (2, "Avalonian"), (1, "Briton")),
            new(6, "Cleric", (2, "Avalonian"), (1, "Briton"), (3, "Highlander")),
            new(7, "Wizard", (2, "Avalonian"), (1, "Briton")),
            new(8, "Sorcerer", (2, "Avalonian"), (1, "Briton"), (13, "Inconnu"), (4, "Saracen")),
            new(9, "Infiltrator", (1, "Briton"), (13, "Inconnu"), (4, "Saracen")),
            new(10, "Friar", (1, "Briton")),
            new(11, "Mercenary", (2, "Avalonian"), (1, "Briton"), (3, "Highlander"), (13, "Inconnu"), (4, "Saracen")),
            new(12, "Necromancer", (1, "Briton"), (13, "Inconnu"), (4, "Saracen")),
            new(13, "Cabalist", (2, "Avalonian"), (1, "Briton"), (13, "Inconnu"), (4, "Saracen")),
            new(19, "Reaver", (1, "Briton"), (13, "Inconnu"), (4, "Saracen")),
        ],
        [2] =
        [
            new(21, "Thane", (7, "Dwarf"), (5, "Norseman"), (6, "Troll")),
            new(22, "Warrior", (7, "Dwarf"), (8, "Kobold"), (5, "Norseman"), (6, "Troll"), (14, "Valkyn")),
            new(23, "Shadowblade", (8, "Kobold"), (5, "Norseman"), (14, "Valkyn")),
            new(24, "Skald", (7, "Dwarf"), (8, "Kobold"), (5, "Norseman"), (6, "Troll")),
            new(25, "Hunter", (7, "Dwarf"), (8, "Kobold"), (5, "Norseman"), (14, "Valkyn")),
            new(26, "Healer", (7, "Dwarf"), (5, "Norseman")),
            new(27, "Spiritmaster", (8, "Kobold"), (5, "Norseman")),
            new(28, "Shaman", (8, "Kobold"), (6, "Troll")),
            new(29, "Runemaster", (7, "Dwarf"), (8, "Kobold"), (5, "Norseman")),
            new(30, "Bonedancer", (8, "Kobold"), (6, "Troll"), (14, "Valkyn")),
            new(31, "Berserker", (7, "Dwarf"), (5, "Norseman"), (6, "Troll"), (14, "Valkyn")),
            new(32, "Savage", (7, "Dwarf"), (8, "Kobold"), (5, "Norseman"), (6, "Troll"), (14, "Valkyn")),
        ],
        [3] =
        [
            new(40, "Eldritch", (11, "Elf"), (12, "Lurikeen")),
            new(41, "Enchanter", (11, "Elf"), (12, "Lurikeen")),
            new(42, "Mentalist", (9, "Celt"), (11, "Elf"), (12, "Lurikeen")),
            new(43, "Blademaster", (9, "Celt"), (11, "Elf"), (10, "Firbolg")),
            new(44, "Hero", (9, "Celt"), (10, "Firbolg"), (12, "Lurikeen"), (15, "Sylvan")),
            new(45, "Champion", (9, "Celt"), (11, "Elf"), (12, "Lurikeen")),
            new(46, "Warden", (9, "Celt"), (10, "Firbolg"), (15, "Sylvan")),
            new(47, "Druid", (9, "Celt"), (10, "Firbolg"), (15, "Sylvan")),
            new(48, "Bard", (9, "Celt"), (10, "Firbolg")),
            new(49, "Nightshade", (11, "Elf"), (12, "Lurikeen")),
            new(50, "Ranger", (9, "Celt"), (11, "Elf"), (12, "Lurikeen")),
            new(55, "Animist", (9, "Celt"), (10, "Firbolg"), (15, "Sylvan")),
            new(56, "Valewalker", (9, "Celt"), (10, "Firbolg"), (15, "Sylvan")),
            // (The Sluaghbinder is discontinued, owner 2026-10-30.)
        ],
    };

    /// <summary>The classes the server offers in a realm (1 Albion, 2 Midgard, 3 Hibernia), as (id, name), in the order of the game.</summary>
    internal static IReadOnlyList<(int Id, string Name)> ClassesOf(int realm) =>
        Choices.TryGetValue(realm, out Choice[]? choices) ? choices.Select(choice => (choice.ClassId, choice.ClassName)).ToList() : [];

    /// <summary>Every class with its realm, for the dashboard's class picker.</summary>
    internal static IReadOnlyList<(int Realm, int ClassId, string ClassName)> AllClasses() =>
        Choices.OrderBy(pair => pair.Key)
            .SelectMany(pair => pair.Value.Select(choice => (pair.Key, choice.ClassId, choice.ClassName)))
            .ToList();

    /// <summary>The class name of a class in a realm, or null when the class is not offered there.</summary>
    internal static string? ClassNameOf(int realm, int classId) =>
        Choices.TryGetValue(realm, out Choice[]? choices)
            ? choices.FirstOrDefault(choice => choice.ClassId == classId)?.ClassName
            : null;

    /// <summary>
    /// The experience a new character at this level starts with, from the server's GamePlayer.XPForLevel table: the threshold of the
    /// level itself (0 at level 1, the table's level-50 cap at level 50).
    /// </summary>
    internal static long ExperienceForLevel(int level) =>
        level switch
        {
            < 1 => 0L,
            >= 50 => ExperienceTable[50],
            _ => ExperienceTable[level - 1],
        };

    private static readonly long[] ExperienceTable =
    [
        0, 50, 250, 850, 2300, 6350, 15950, 37950, 88950, 203950, 459950, 839950, 1399950,
        2199950, 3399950, 5199950, 7899950, 11799950, 17499950, 25899950, 38199950, 54699950,
        76999950, 106999950, 146999950, 199999950, 269999950, 359999950, 479999950, 639999950,
        849999950, 1119999950, 1469999950, 1929999950, 2529999950, 3319999950, 4299999950,
        5499999950, 6899999950, 8599999950, 12899999950, 20699999950, 29999999950, 40799999950,
        53999999950, 69599999950, 88499999950, 110999999950, 137999999950, 169999999950,
    ];

    private static readonly IReadOnlyDictionary<(int Realm, int Gender), (string[] Starts, string[] Middles, string[] Ends)> Names =
        new Dictionary<(int, int), (string[], string[], string[])>
        {
            [(1, 1)] = (["Ald", "Ber", "Ced", "Ed", "Gar", "God", "Har", "Leof", "Os", "Ran", "Ren", "Thed", "Wil"], ["", "a", "e", "en", "er", "i", "o"], ["bert", "ric", "win", "mund", "ward", "frey", "ren", "well", "red", "helm"]),
            [(1, 2)] = (["Ada", "Ael", "Ela", "Eve", "Gis", "Isa", "Lina", "Mara", "Ros", "Ser", "Thea", "Ys"], ["", "a", "e", "el", "en", "i", "o"], ["bel", "beth", "lyn", "wen", "ette", "ine", "ora", "elle", "ith", "anne"]),
            [(2, 1)] = (["Arn", "Bjorn", "Dag", "Egil", "Eirik", "Finn", "Gorm", "Hald", "Ivar", "Knut", "Rag", "Sig", "Tor", "Ulf"], ["", "a", "e", "ge", "i", "un"], ["ar", "bjorn", "brand", "grim", "mund", "rik", "sten", "ulf", "vald", "var"]),
            [(2, 2)] = (["Astr", "Bry", "Dag", "Eir", "Fre", "Gud", "Hild", "Ing", "Kara", "Liv", "Rag", "Sig", "Siv", "Yr"], ["", "a", "e", "i", "un"], ["a", "dis", "frid", "gerd", "hild", "run", "rid", "veig", "borg", "ny"]),
            [(3, 1)] = (["Aed", "Bran", "Cael", "Ciar", "Con", "Dair", "Eog", "Ferg", "Lorc", "Nial", "Ois", "Rian", "Tad"], ["", "a", "e", "el", "in", "o"], ["an", "dan", "gan", "gus", "lan", "nan", "ren", "ric", "ron", "van"]),
            [(3, 2)] = (["Aine", "Bria", "Cao", "Deir", "Eil", "Fia", "Mae", "Muir", "Nia", "Orla", "Rois", "Sao", "Una"], ["", "a", "e", "el", "in", "ri"], ["a", "bhe", "dra", "la", "lin", "na", "ra", "rin", "se", "wen"]),
        };

    private static readonly IReadOnlyDictionary<int, string[]> NameBridges = new Dictionary<int, string[]>
    {
        [1] = ["", "al", "en", "is", "or"],
        [2] = ["", "ar", "en", "ild", "un"],
        [3] = ["", "ae", "el", "in", "or"],
    };

    // Owner 2026-10-28: the server's roster should keep the proportions of the perfect party of eight: one speed song, two who
    // heal, one who can mez or root, one tank and three attackers. The roles are those of the server's RvR rosters
    // (AutonomousRvrRoster): a class counts in every role it has, and a Paladin is a tank, not a healer.
    [Flags]
    internal enum Role { None = 0, Speed = 1, Healer = 2, Control = 4, Tank = 8, Attacker = 16, Stealth = 32 }

    private static readonly IReadOnlySet<int> SpeedClasses = new HashSet<int> { 4, 24, 48 };
    // The healers are the Cleric, Friar, Druid, Warden, Healer and Shaman. Owner 2026-11-11: the Friar heals (it was an attacker
    // since 2026-10-28); the server's AutonomousRvrRoster.IsHealerClass says the same.
    private static readonly IReadOnlySet<int> HealerClasses = new HashSet<int> { 6, 10, 47, 46, 26 };

    // Owner 2026-11-11: the healers of Albion are two thirds Cleric and one third Friar. Inside the healer share each of the two
    // has its own part (Cleric 2/3 of 2/8, Friar 1/3 of 2/8) instead of the share being filled by either. Owner 2026-11-16: Hibernia
    // the same, the Druid as the Cleric and the Warden as the Friar. Midgard (owner 2026-11-21): the Healer two thirds and the Shaman a third. The rule applies only to a pool that
    // holds both classes of a pair.
    private static readonly IReadOnlyDictionary<int, double> HealerSplit = new Dictionary<int, double>
        { [6] = 2 / 3d, [10] = 1 / 3d, [47] = 2 / 3d, [46] = 1 / 3d, [26] = 1.0d };
    private static readonly (int Main, int Second)[] HealerPairs = [(6, 10), (47, 46)];
    // Albion tanks with the Paladin alone (owner 2026-10-28).
    private static readonly IReadOnlySet<int> TankClasses = new HashSet<int> { 1, 22, 21, 44, 45, 63 };
    // Who mezzes or roots in a party. Albion: the Sorcerer and the Theurgist only (owner 2026-10-28); the others from the game's
    // spell lines (Midgard Spiritmaster and Runemaster only; Hibernia Enchanter and Mentalist). Owner 2026-11-16:
    // the Druid, the Bard, the Skald, the Healer and the Shaman do not control (Hibernia is treated like Albion, the Skald like the Minstrel). The Bonedancer is an attacker only (owner 2026-10-28).
    private static readonly IReadOnlySet<int> ControlClasses = new HashSet<int> { 5, 8, 27, 28, 41, 42 };

    /// <summary>
    /// Owner 2026-11-22: Midgard's control share (2/8) is the Spiritmaster (27) and the Shaman (28); the Runemaster (29) is an
    /// attacker, as the Berserker and the Savage. No class is both a control and an attacker in Midgard.
    /// </summary>
    private static readonly IReadOnlySet<int> ControlAttackerClasses = new HashSet<int>();

    /// <summary>
    /// Owner 2026-11-21: how the classes that attack fight, for the attackers' share: two thirds go to the melee (Armsman 2, Mercenary 11,
    /// Reaver 19, Warrior 22, Berserker 31, Savage 32, Blademaster 43, Valewalker 56) and a third to the casters (Wizard 7, Cabalist 13,
    /// Necromancer 12, Spiritmaster 27, Shaman 28, Runemaster 29, Bonedancer 30, Eldritch 40, Animist 55), as the three attacker places
    /// of a party (AutonomousRvrRoster.WantedMelee and WantedCasters). The stealth classes are neither.
    /// </summary>
    private static readonly IReadOnlySet<int> MeleeAttackers = new HashSet<int> { 2, 11, 19, 22, 31, 32, 43, 56 };

    private static readonly IReadOnlySet<int> CasterAttackers = new HashSet<int> { 7, 13, 12, 27, 28, 29, 30, 40, 55 };

    /// <summary>The melee's part of the attackers' share (two of the three attacker places of a party).</summary>
    private const double MeleeShare = 2 / 3d;

    /// <summary>The Necromancer (12), the Bonedancer (30) and the Animist (55): few of them are made (owner 2026-11-16).</summary>
    private static readonly IReadOnlySet<int> CappedClasses = new HashSet<int> { 12, 30, 55 };

    /// <summary>The most of a realm's roster each capped class may be: 2%.</summary>
    internal const double CappedClassMaxShare = 0.02;

    /// <summary>
    /// Owner 2026-11-22: the stealth classes (Scout 3, Infiltrator 9, Shadowblade 23, Hunter 25, Nightshade 49, Ranger 50) are 3%
    /// of the requested normal bots, created in addition to them: a request of 100 bots makes 100 normal bots and 3 stealth bots.
    /// The Minstrel, the speed class of Albion, is not one of them.
    /// </summary>
    private static readonly IReadOnlySet<int> StealthClasses = new HashSet<int> { 3, 9, 23, 25, 49, 50 };

    internal const double StealthShare = 0.03;

    internal static bool IsStealthClass(int classId) => StealthClasses.Contains(classId);

    /// <summary>The stealth bots still to add so that a realm with this many normal bots reaches the 3% share. The stealth bots
    /// already in the realm count; a realm already at or above the share gets none.</summary>
    internal static int StealthToAdd(int normalBots, int stealthBots) =>
        Math.Max(0, (int)Math.Ceiling(normalBots * StealthShare) - stealthBots);

    /// <summary>The Thane (21) and the Warrior (22), the two tanks of Midgard.</summary>
    private const int ThaneId = 21, WarriorId = 22;

    internal static Role RolesOf(int classId)
    {
        Role roles = Role.None;
        if (SpeedClasses.Contains(classId)) roles |= Role.Speed;
        if (HealerClasses.Contains(classId)) roles |= Role.Healer;
        if (ControlClasses.Contains(classId)) roles |= Role.Control;
        if (TankClasses.Contains(classId)) roles |= Role.Tank;
        if (StealthClasses.Contains(classId)) return Role.Stealth;
        // Whoever has no other role attacks.
        if (roles == Role.None) roles |= Role.Attacker;
        return roles;
    }

    // What the roster of one realm should hold, as a share of its bots: speed 1/8, healers 2/8, control 1/8, tanks 1/8 and
    // attackers (classes with no role) 3/8. Owner 2026-11-22: the stealth classes take no share of any realm; they will be
    // introduced later with dedicated functions.
    private static readonly (Role Role, double Share)[] Targets =
    [
        (Role.Speed, 1 / 8d), (Role.Healer, 2 / 8d), (Role.Control, 1 / 8d), (Role.Tank, 1 / 8d), (Role.Attacker, 3 / 8d)
    ];

    /// <summary>Owner 2026-11-22: Midgard's party of eight has two healers, two controllers, one tank, one speed and two attackers
    /// (one caster and one melee).</summary>
    private static readonly (Role Role, double Share)[] MidgardTargets =
    [
        (Role.Speed, 1 / 8d), (Role.Healer, 2 / 8d), (Role.Control, 2 / 8d), (Role.Tank, 1 / 8d), (Role.Attacker, 2 / 8d)
    ];

    /// <summary>
    /// The class that fills the largest gap between the realm's roster (class id to number of bots) and the proportions of
    /// the perfect party of eight; a tie, or a roster with no gap, is settled at random. The counts are not changed.
    /// Owner 2026-11-21 (every realm): the attackers' share (less the capped classes') is two thirds melee and a third casters, as the
    /// three attacker places of a party are two melee and one caster; each part is cut in equal parts between its classes, the pure
    /// attackers and the ones that have another place first (the Warrior, the Spiritmaster, the Runemaster, the Shaman). A class that has
    /// another place first holds it on top of its part (a Shaman: the third of the healer share, then its part of the attackers). A
    /// class's gap is what it lacks of its own total, so the order the roster is built in does not give one class more.
    /// </summary>
    internal static int ChooseBalancedClass(IReadOnlyCollection<int> classIds, IReadOnlyDictionary<int, int> counts, Random random)
    {
        int total = counts.Values.Sum() + 1;
        bool midgard = classIds.Any(id => id is 26 or 28 or 31 or 32);
        (Role Role, double Share)[] targets = midgard ? MidgardTargets : Targets;
        // Owner 2026-11-16: the Necromancer, the Bonedancer and the Animist are at most 2% of a realm's roster each; a class
        // already at its share is not rolled, so a small roster has none of them yet.
        // Owner 2026-11-22: the stealth classes take no share in any realm; the roster never rolls one.
        int[] ids = classIds.Where(id => !StealthClasses.Contains(id) && (!CappedClasses.Contains(id) ||
            (counts.TryGetValue(id, out int existing) ? existing : 0) + 1 <= CappedClassMaxShare * total)).ToArray();
        int Count(int id) => counts.TryGetValue(id, out int have) ? have : 0;
        double ShareOf(Role role) => targets.First(target => target.Role == role).Share * total;

        // The classes with a place of their own that can also attack, and the part of that place each holds (owner 2026-11-16: the
        // Warrior tanks half of the tank share with the Thane; 2026-11-22: Midgard's Warrior is the tank alone and the control share
        // is the Spiritmaster's and the Shaman's).
        bool warriorFlexes = !midgard && ids.Contains(WarriorId) && ids.Contains(ThaneId);
        bool controlFlexes = !midgard && ControlAttackerClasses.All(ids.Contains);
        bool Flexes(int id) => id == WarriorId && warriorFlexes || ControlAttackerClasses.Contains(id) && controlFlexes;
        double Part(int id) =>
            id == WarriorId ? ShareOf(Role.Tank) / 2 :
            ShareOf(Role.Control) / Math.Max(1, ControlAttackerClasses.Count);

        // The attackers' share, less what the capped classes will hold, in equal parts for every class that can attack.
        // Counted on the pool's capped classes, not on the ones still rolled: a capped class that reached its 2% keeps its place in the
        // share, and one over it (an old roster) holds what it has.
        double capped = classIds.Where(CappedClasses.Contains).Sum(id => Math.Max(CappedClassMaxShare * total, Count(id)));
        int[] attackers = ids.Where(id => !CappedClasses.Contains(id) && (Flexes(id) || RolesOf(id).HasFlag(Role.Attacker))).ToArray();
        // Owner 2026-11-22: Midgard has two attacker places, one melee and one caster; Albion and Hibernia keep two melee and one caster.
        int[] melee = attackers.Where(MeleeAttackers.Contains).ToArray();
        int[] casters = attackers.Where(CasterAttackers.Contains).ToArray();
        bool byType = melee.Length > 0 && casters.Length > 0 && melee.Length + casters.Length == attackers.Length;
        double attackShare = ShareOf(Role.Attacker);
        double meleeShare = midgard ? 0.5 : MeleeShare;
        double Quota(int id) =>
            attackers.Length == 0 ? 0 :
            !byType ? Math.Max(0, attackShare - capped) / attackers.Length :
            MeleeAttackers.Contains(id) ? attackShare * meleeShare / melee.Length :
            Math.Max(0, attackShare * (1 - meleeShare) - capped) / casters.Length;

        double Have(Role role) =>
            counts.Where(pair => !Flexes(pair.Key) && RolesOf(pair.Key).HasFlag(role)).Sum(pair => pair.Value);
        double Gap(Role role) => Math.Max(0, ShareOf(role) - Have(role));
        // A realm whose pool holds the Cleric and the Friar (or the Druid and the Warden) cuts the healer share into one part per
        // class: what each of them lacks of its own part (a class over its part has no gap, even if the other one is far under).
        bool SplitsHealers(int id) => HealerPairs.Any(pair => (pair.Main == id || pair.Second == id) &&
                                                              ids.Contains(pair.Main) && ids.Contains(pair.Second));
        double HealerShare = targets.First(target => target.Role == Role.Healer).Share;
        double ClassGap(int id) => Math.Max(0, HealerShare * HealerSplit[id] * total - Count(id));
        // Owner 2026-11-22: Midgard's two control classes have half the control share each.
        bool SplitsControls(int id) => midgard && (id is 27 or 28);
        double ControlShare = targets.First(target => target.Role == Role.Control).Share;
        double ControlGap(int id) => Math.Max(0, ControlShare * 0.5 * total - Count(id));
        double Score(int id)
        {
            if (Flexes(id))
                return Math.Max(0, Part(id) + Quota(id) - Count(id));
            if (warriorFlexes && id == ThaneId)
                return Math.Max(0, ShareOf(Role.Tank) / 2 - Count(ThaneId));
            if (CappedClasses.Contains(id))
                return Math.Max(0, CappedClassMaxShare * total - Count(id));
            if (attackers.Contains(id))
                return Math.Max(0, Quota(id) - Count(id));
            Role roles = RolesOf(id);
            return targets.Where(target => roles.HasFlag(target.Role) && target.Role != Role.Attacker).Sum(target =>
                target.Role == Role.Healer && SplitsHealers(id) ? ClassGap(id) :
                target.Role == Role.Control && SplitsControls(id) ? ControlGap(id) : Gap(target.Role));
        }
        double best = ids.Max(Score);
        if (best <= 0) return ids[random.Next(ids.Length)];
        int[] top = ids.Where(id => Score(id) >= best - 1e-9).ToArray();
        return top[random.Next(top.Length)];
    }

    public static Identity Generate(int realm, ISet<string> reservedNames, bool allowSluaghbinder = true) =>
        Create(realm, reservedNames, allowSluaghbinder, null);

    /// <summary>As <see cref="Generate"/>, but the class is the one the realm's roster (class id to number of bots, updated
    /// here) lacks most for the proportions of the perfect party of eight.</summary>
    public static Identity GenerateBalanced(int realm, ISet<string> reservedNames, bool allowSluaghbinder,
        IDictionary<int, int> classCounts) => Create(realm, reservedNames, allowSluaghbinder, classCounts);

    /// <summary>Owner 2026-11-22: a stealth bot added on top of the requested normal roster; the two stealth classes of the realm
    /// take turns by count.</summary>
    public static Identity GenerateStealth(int realm, ISet<string> reservedNames, bool allowSluaghbinder,
        IDictionary<int, int> classCounts) => Create(realm, reservedNames, allowSluaghbinder, classCounts, stealth: true);

    /// <summary>Owner 2026-11-26: a bot of the class the dashboard's owner picked, with a valid race and a unique name.</summary>
    public static Identity GenerateClass(int realm, int classId, ISet<string> reservedNames, bool allowSluaghbinder = true)
    {
        // The "no custom class" edition (0.33, 0.34, 0.35; classes/enable_sluaghbinder = False) never uses class 63.
        Choice? choice = Choices.TryGetValue(realm, out Choice[]? pool)
            ? pool.FirstOrDefault(entry => entry.ClassId == classId && (allowSluaghbinder || entry.ClassId != 63))
            : null;
        if (choice == null)
            throw new ArgumentOutOfRangeException(nameof(classId), $"Class {classId} is not offered in realm {realm}.");
        return CreateIdentity(realm, choice, reservedNames);
    }

    private static Identity Create(int realm, ISet<string> reservedNames, bool allowSluaghbinder,
        IDictionary<int, int>? classCounts, bool stealth = false)
    {
        // The "no custom class" edition (0.33, 0.34, 0.35; classes/enable_sluaghbinder = False) never rolls class 63.
        Choice[] pool = allowSluaghbinder ? Choices[realm] : Choices[realm].Where(entry => entry.ClassId != 63).ToArray();
        if (stealth)
        {
            pool = pool.Where(entry => StealthClasses.Contains(entry.ClassId)).ToArray();
            if (pool.Length == 0) throw new InvalidOperationException($"No stealth class exists for realm {realm}.");
        }
        Choice choice;
        if (classCounts == null)
            choice = pool[Random.Shared.Next(pool.Length)];
        else if (stealth)
        {
            // The stealth classes are not in the party's proportions: take the one the realm has made least so far.
            int Have(Choice entry) => classCounts.TryGetValue(entry.ClassId, out int have) ? have : 0;
            int fewest = pool.Min(Have);
            Choice[] least = pool.Where(entry => Have(entry) == fewest).ToArray();
            choice = least[Random.Shared.Next(least.Length)];
        }
        else
        {
            // Rolled once: the choice is random among equal gaps, so asking again for each class would not agree with itself.
            int classId = ChooseBalancedClass(pool.Select(entry => entry.ClassId).ToArray(),
                (IReadOnlyDictionary<int, int>)classCounts, Random.Shared);
            choice = pool.First(entry => entry.ClassId == classId);
        }
        if (classCounts != null)
            classCounts[choice.ClassId] = (classCounts.TryGetValue(choice.ClassId, out int existing) ? existing : 0) + 1;
        return CreateIdentity(realm, choice, reservedNames);
    }

    private static Identity CreateIdentity(int realm, Choice choice, ISet<string> reservedNames)
    {
        int gender = Random.Shared.Next(1, 3);
        var race = choice.Races[Random.Shared.Next(choice.Races.Length)];
        var parts = Names[(realm, gender)];
        string[] bridges = NameBridges[realm];
        for (int attempt = 0; attempt < 1024; attempt++)
        {
            string name = Normalize(parts.Starts[Random.Shared.Next(parts.Starts.Length)] +
                                    parts.Middles[Random.Shared.Next(parts.Middles.Length)] +
                                    bridges[Random.Shared.Next(bridges.Length)] +
                                    parts.Ends[Random.Shared.Next(parts.Ends.Length)]);
            if (reservedNames.Add(name))
                return new(name, realm, gender, choice.ClassId, choice.ClassName, race.Id, race.Name);
        }

        foreach (string start in parts.Starts)
        foreach (string middle in parts.Middles)
        foreach (string bridge in bridges)
        foreach (string end in parts.Ends)
        {
            string name = Normalize(start + middle + bridge + end);
            if (reservedNames.Add(name))
                return new(name, realm, gender, choice.ClassId, choice.ClassName, race.Id, race.Name);
        }
        throw new InvalidOperationException("The name generator could not find another unique realm-appropriate name.");
    }

    private static string Normalize(string raw)
    {
        string collapsed = raw.Replace("aa", "a", StringComparison.OrdinalIgnoreCase)
            .Replace("ee", "e", StringComparison.OrdinalIgnoreCase)
            .Replace("ii", "i", StringComparison.OrdinalIgnoreCase);
        return char.ToUpperInvariant(collapsed[0]) + collapsed[1..].ToLowerInvariant();
    }
}
