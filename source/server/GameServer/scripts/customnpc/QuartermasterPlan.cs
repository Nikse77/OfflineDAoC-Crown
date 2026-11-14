using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-10: the bonuses of the level 50 set the Realm Quartermaster sells. Pure: given what a class needs, it spreads
    /// the largest total the game counts (the item caps of level 50) over the pieces of armour and jewelry, so that no piece holds
    /// more than <see cref="MaxLines"/> bonuses and none holds the same bonus twice.
    /// </summary>
    public static class QuartermasterPlan
    {
        /// <summary>Bonus lines an item can carry (Bonus1..Bonus10).</summary>
        public const int MaxLines = 10;

        /// <summary>Level of the set.</summary>
        public const int SetLevel = 50;

        /// <summary>Owner 2026-11-14: the "% bonus" of every piece (the one the Enchanter gives at level 50). A piece copied from an item
        /// that was never enchanted showed 0% while the others showed 35%; it makes the enemy miss more, so every piece has it.</summary>
        public const int PieceBonus = 35;

        /// <summary>What the set should reach in total for one property, and the most one piece gives of it.</summary>
        public readonly record struct Target(eProperty Property, int Total, int Chunk);

        /// <summary>One bonus line of one piece.</summary>
        public readonly record struct Line(eProperty Property, int Value);

        /// <summary>Item caps at level 50, as the property calculators apply them.</summary>
        public static int StatCap => (int)(SetLevel * 1.5);          // 75
        public static int StatCapIncrease => SetLevel / 2 + 1;       // 26
        public static int HitsCap => SetLevel * 4;                   // 200
        public static int HitsCapIncrease => SetLevel * 4;           // 200
        public static int ResistCap => SetLevel / 2 + 1;             // 26
        public static int PowerFlatCap => SetLevel / 2 + 1;          // 26
        public static int SkillCap => SetLevel / 5 + 1;              // 11
        public static int FocusLevel => SetLevel;                    // fifty levels of focus

        /// <summary>The property that raises the item cap of a stat, or null for a stat that has none.</summary>
        public static eProperty? CapIncreaseOf(eProperty stat) =>
            stat >= eProperty.Stat_First && stat <= eProperty.Stat_Last
                ? eProperty.StatCapBonus_First + (stat - eProperty.Stat_First)
                : stat == eProperty.Acuity ? eProperty.AcuCapBonus
                : null;

        private static readonly eProperty[] Resists =
        [
            eProperty.Resist_Body, eProperty.Resist_Cold, eProperty.Resist_Crush, eProperty.Resist_Energy, eProperty.Resist_Heat,
            eProperty.Resist_Matter, eProperty.Resist_Slash, eProperty.Resist_Spirit, eProperty.Resist_Thrust,
        ];

        /// <summary>
        /// The targets of a class, most important first: its stats (the three it uses and the stat of its power), constitution,
        /// dexterity and quickness, hit points, power for a class that has a pool, the nine resists and "all skills".
        /// </summary>
        public static List<Target> TargetsFor(eProperty primary, eProperty secondary, eProperty tertiary, eProperty? manaStat, bool hasPower)
        {
            var stats = new List<eProperty>();
            void Add(eProperty? stat)
            {
                if (stat is { } value && value != 0 && !stats.Contains(value))
                    stats.Add(value);
            }

            Add(manaStat);
            Add(primary);
            Add(secondary);
            Add(tertiary);
            Add(eProperty.Constitution);
            Add(eProperty.Dexterity);
            Add(eProperty.Quickness);

            var targets = new List<Target>();
            foreach (eProperty stat in stats)
            {
                targets.Add(new Target(stat, StatCap, 15)); // owner 2026-11-10: no cap-increase bonuses
            }

            targets.Add(new Target(eProperty.MaxHealth, HitsCap, 40));
            if (hasPower)
                targets.Add(new Target(eProperty.MaxMana, PowerFlatCap, 7));
            foreach (eProperty resist in Resists)
                targets.Add(new Target(resist, ResistCap, 7));
            // Owner 2026-11-10: "all skills" raises every skill of the class, Stealth and Instruments too (item cap 11).
            targets.Add(new Target(eProperty.AllSkills, SkillCap, 4));
            // Owner 2026-11-10: strength for every class that does not use it, as much as fits (last, so nothing else gives way).
            if (!stats.Contains(eProperty.Strength))
                targets.Add(new Target(eProperty.Strength, StatCap, 15));
            return targets;
        }

        /// <summary>Splits a total into the fewest parts of at most <paramref name="chunk"/>, as equal as possible.</summary>
        public static int[] Split(int total, int chunk)
        {
            if (total <= 0 || chunk <= 0)
                return [];
            int parts = (total + chunk - 1) / chunk;
            var result = new int[parts];
            for (int i = 0; i < parts; i++)
                result[i] = total / parts + (i < total % parts ? 1 : 0);
            return result;
        }

        /// <summary>
        /// Spreads the targets over <paramref name="pieces"/> pieces: line after line, each on the next piece that has room and does
        /// not carry that property yet. Whatever does not fit is left out (the last targets, the least important).
        /// </summary>
        public static List<Line>[] Distribute(IReadOnlyList<Target> targets, int pieces)
        {
            var result = new List<Line>[pieces];
            for (int i = 0; i < pieces; i++)
                result[i] = [];

            int cursor = 0;
            foreach (Target target in targets)
            {
                foreach (int value in Split(target.Total, target.Chunk))
                {
                    for (int tries = 0; tries < pieces; tries++)
                    {
                        int index = (cursor + tries) % pieces;
                        if (result[index].Count >= MaxLines || result[index].Any(line => line.Property == target.Property))
                            continue;
                        result[index].Add(new Line(target.Property, value));
                        cursor = (index + 1) % pieces;
                        break;
                    }
                }
            }
            return result;
        }

        /// <summary>The total of one property over all pieces.</summary>
        public static int TotalOf(IEnumerable<IEnumerable<Line>> pieces, eProperty property) =>
            pieces.SelectMany(piece => piece).Where(line => line.Property == property).Sum(line => line.Value);
    }
}
