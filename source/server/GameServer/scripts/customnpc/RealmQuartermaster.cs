using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-10: sells a level 50 set made for the class of the player, one gold a piece: armour of the best kind the class
    /// wears, jewelry, a shield and the weapons the class uses, each at quality 100 with the largest bonuses the game counts at level
    /// 50 spread over the whole set (<see cref="QuartermasterPlan"/>). A weapon is chosen by kind (slash, thrust...): two of the kind
    /// at different speeds. The pieces cannot be traded or put on the Realm Exchange; they can be sold to a merchant. Only a player
    /// buys here: gamebots and companions never talk to it. Owner 2026-11-10: a player of any level may buy; the items are level 50
    /// and the server does not hold a lower level back from wearing them.
    /// </summary>
    public class RealmQuartermaster : GameNPC
    {
        /// <summary>Put before the name of the model a piece is made from.</summary>
        public const string NamePrefix = "Quartermaster's ";

        /// <summary>The price of one piece: one gold.</summary>
        public static long PiecePrice => Money.GetMoney(0, 0, 1, 0, 0);

        private sealed record Piece(string Label, int ItemType, bool Armor);

        // Fixed order: the plan gives each piece its lines by position.
        private static readonly Piece[] Pieces =
        [
            new("head", 21, true), new("hands", 22, true), new("feet", 23, true), new("torso", 25, true), new("legs", 27, true),
            new("arms", 28, true),
            new("jewel", 24, false), new("neck", 29, false), new("cloak", 26, false), new("belt", 32, false),
            new("left bracer", 33, false), new("right bracer", 33, false), new("left ring", 35, false), new("right ring", 35, false),
        ];

        private static readonly int[] ArmorKinds =
        [
            (int)eObjectType.Plate, (int)eObjectType.Scale, (int)eObjectType.Chain, (int)eObjectType.Reinforced,
            (int)eObjectType.Studded, (int)eObjectType.Leather, (int)eObjectType.Cloth,
        ];

        // Where weapons stand: one hand, both hands (also staffs and instruments), distance; the shield has the left hand.
        private const int OneHandItemType = 10;
        private static readonly int[] WeaponItemTypes = [OneHandItemType, 12, 13];
        private const int LeftHandItemType = 11;

        /// <summary>One piece of a set, ready to be given.</summary>
        private sealed record Entry(string Group, string Label, DbItemUnique Item);

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            TurnTo(player, 500);
            string kinds = string.Join(", ", BuildSet(player).Where(entry => entry.Group != "armor" && entry.Group != "jewelry" &&
                entry.Group != "shield").Select(entry => entry.Group).Distinct().Select(kind => $"[{kind}]"));
            Say(player, $"A full set for a {player.CharacterClass.Name}, made to the best this world allows, one gold a piece.\n\n" +
                        "[armor] - six pieces\n[jewelry] - eight pieces\n[shield]\n" +
                        (kinds.Length > 0 ? $"Weapons, at different speeds (one-hand weapons at three): {kinds}\n" : string.Empty) +
                        "[everything] - armor, jewelry, shield and every weapon above\n\n" +
                        "Or one piece: head, hands, feet, torso, legs, arms, jewel, neck, cloak, belt, left bracer, right bracer, left ring, right ring.\n" +
                        "They cannot be traded; a merchant will buy them back.");
            return true;
        }

        public override bool WhisperReceive(GameLiving source, string str)
        {
            if (!base.WhisperReceive(source, str) || source is not GamePlayer player)
                return false;

            TurnTo(player.X, player.Y);
            string text = (str ?? string.Empty).Trim().ToLowerInvariant();
            if (text == "armour")
                text = "armor";
            List<DbItemUnique> items = BuildSet(player)
                .Where(entry => text == "everything" || entry.Group == text || entry.Label == text)
                .Select(entry => entry.Item)
                .ToList();

            if (items.Count == 0)
            {
                Say(player, "I do not know what you mean.");
                return false;
            }

            return Sell(player, items);
        }

        private bool Sell(GamePlayer player, List<DbItemUnique> items)
        {
            int given = 0;
            foreach (DbItemUnique unique in items)
            {
                if (!player.RemoveMoney(PiecePrice))
                {
                    Say(player, given == 0 ? "That costs one gold a piece, and you do not have it." : $"You ran out of gold after {given} pieces.");
                    break;
                }

                DbInventoryItem item = GameInventoryItem.Create(unique as DbItemTemplate);
                if (!player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, item))
                {
                    player.AddMoney(PiecePrice);
                    Say(player, given == 0 ? "Your backpack is full." : $"Your backpack is full after {given} pieces; I kept the rest.");
                    break;
                }

                given++;
            }

            if (given > 0)
            {
                player.Out.SendUpdateMoney();
                Say(player, given == 1 ? "Here it is." : $"Here are {given} pieces.");
            }
            return given > 0;
        }

        /// <summary>
        /// The whole set of a player. The bonuses are spread over the pieces of armour and jewelry; the shield, weapons and
        /// instruments carry only their own skill. Pieces for which no model exists are left out and the bonuses go to the others.
        /// </summary>
        private static List<Entry> BuildSet(GamePlayer player)
        {
            var models = new List<(string Group, string Label, DbItemTemplate Model)>();
            foreach (Piece piece in Pieces)
            {
                DbItemTemplate model = piece.Armor ? BestArmor(player, piece.ItemType) : BestJewelry(player, piece.ItemType);
                if (model != null)
                    models.Add((piece.Armor ? "armor" : "jewelry", piece.Label, model));
            }

            DbItemTemplate shield = Best(Candidates(player, LeftHandItemType, (int)eObjectType.Shield));
            if (shield != null)
                models.Add(("shield", "shield", shield));

            // Weapons by kind: two of the kind at the fastest and the slowest speed there is, each the best of its speed.
            var weapons = new List<(string Group, string Label, DbItemTemplate Model, int Place)>();
            foreach (int itemType in WeaponItemTypes)
            {
                foreach (IGrouping<int, DbItemTemplate> kind in Candidates(player, itemType, null)
                             .Where(template => template.Object_Type is >= (int)eObjectType._FirstWeapon and <= (int)eObjectType._LastWeapon ||
                                                template.Object_Type == (int)eObjectType.Instrument)
                             .GroupBy(template => template.Object_Type))
                {
                    string name = KindName((eObjectType)kind.Key);
                    List<DbItemTemplate> bySpeed = kind.GroupBy(template => template.SPD_ABS)
                        .OrderBy(group => group.Key)
                        .Select(group => group.OrderByDescending(template => template.DPS_AF).First())
                        .ToList();
                    DbItemTemplate fast = bySpeed.First();
                    DbItemTemplate slow = bySpeed.Last();
                    if (kind.Key == (int)eObjectType.Instrument)
                    {
                        // The kind of instrument is in DPS_AF (1 drum, 2 lute, 3 flute, 4 harp); every class that plays may use any.
                        foreach (IGrouping<int, DbItemTemplate> instrument in kind.GroupBy(template => template.DPS_AF).OrderBy(group => group.Key))
                        {
                            string instrumentName = instrument.Key switch { 1 => "drum", 2 => "lute", 3 => "flute", _ => "harp" };
                            weapons.Add((instrumentName, instrumentName, instrument.OrderBy(template => template.Name).First(), 2));
                            }
                    }
                    else
                    {
                        weapons.Add((name, name + " fast", fast, 0));
                        // Owner 2026-11-15: a one-hand weapon also comes at a middle speed.
                        if (itemType == OneHandItemType && MiddleSpeed(bySpeed) is { } middle)
                            weapons.Add((name, name + " medium", middle, 1));
                        if (slow != fast)
                            weapons.Add((name, name + " slow", slow, 1));
                    }
                }
            }

            // Owner 2026-11-10: a class that fights with two weapons also gets, for each kind, two left-hand weapons (fast and slow).
            if (player.CharacterClass.CanUseLefthandedWeapon)
            {
                foreach (IGrouping<int, DbItemTemplate> kind in Candidates(player, LeftHandItemType, null)
                             .Where(template => template.Object_Type is >= (int)eObjectType._FirstWeapon and <= (int)eObjectType._LastWeapon)
                             .GroupBy(template => template.Object_Type))
                {
                    string name = KindName((eObjectType)kind.Key);
                    List<DbItemTemplate> bySpeed = kind.GroupBy(template => template.SPD_ABS)
                        .OrderBy(group => group.Key)
                        .Select(group => group.OrderByDescending(template => template.DPS_AF).First())
                        .ToList();
                    weapons.Add((name, name + " left fast", bySpeed.First(), 0));
                    if (MiddleSpeed(bySpeed) is { } middle)
                        weapons.Add((name, name + " left medium", middle, 1));
                    if (bySpeed.Last() != bySpeed.First())
                        weapons.Add((name, name + " left slow", bySpeed.Last(), 1));
                }
            }

            // Owner 2026-11-10: a player wears either the weapons and shield or an instrument, so none of them can hold a bonus the
            // set depends on: the 14 pieces of armour and jewelry hold all of it. The weapons carry only the skill of their kind.
            ICharacterClass cls = player.CharacterClass;
            var fixedModels = models.Where(entry => entry.Group is "armor" or "jewelry").ToList();
            QuartermasterPlan.Line[][] plan = PlanFor(cls, fixedModels.Count);
            var set = new List<Entry>();
            for (int i = 0; i < fixedModels.Count; i++)
                set.Add(new Entry(fixedModels[i].Group, fixedModels[i].Label, Make(fixedModels[i].Model, plan[i])));
            foreach (var entry in models.Where(entry => entry.Group == "shield"))
                set.Add(new Entry(entry.Group, entry.Label, Make(entry.Model, [])));
            foreach ((string group, string label, DbItemTemplate model, int place) in weapons)
                set.Add(new Entry(group, label, Make(model, WeaponLines(cls, model))));
            return set;
        }

        /// <summary>
        /// The bonuses a weapon carries: the skill of its kind (+11), the instruments skill on an instrument, and fifty levels of focus
        /// on every line on the staff of a list caster (as the bots' staffs have).
        /// </summary>
        public static List<QuartermasterPlan.Line> WeaponLines(ICharacterClass cls, DbItemTemplate model) =>
            WeaponLines(cls, (eObjectType)model.Object_Type);

        /// <summary>The same for a weapon of a kind (a level 50 companion's weapon is not a template of the table).</summary>
        public static List<QuartermasterPlan.Line> WeaponLines(ICharacterClass cls, eObjectType kind)
        {
            var lines = new List<QuartermasterPlan.Line>();
            switch (kind)
            {
                case eObjectType.Instrument:
                    lines.Add(new(eProperty.Skill_Instruments, QuartermasterPlan.SkillCap));
                    break;
                case eObjectType.Staff:
                    if (cls.ClassType == eClassType.ListCaster && cls.IsFocusCaster)
                        lines.Add(new(eProperty.AllFocusLevels, QuartermasterPlan.FocusLevel));
                    lines.Add(new(eProperty.AllMeleeWeaponSkills, QuartermasterPlan.SkillCap));
                    lines.Add(new(eProperty.Strength, QuartermasterPlan.StatCap)); // owner 2026-11-10: every staff
                    break;
                case eObjectType.Longbow or eObjectType.Fired or eObjectType.Crossbow or eObjectType.CompositeBow or eObjectType.RecurvedBow:
                    lines.Add(new(eProperty.AllArcherySkills, QuartermasterPlan.SkillCap));
                    break;
                default:
                    lines.Add(new(eProperty.AllMeleeWeaponSkills, QuartermasterPlan.SkillCap));
                    break;
            }
            return lines;
        }

        private static string KindName(eObjectType kind) => kind switch
        {
            eObjectType.SlashingWeapon => "slash",
            eObjectType.ThrustWeapon => "thrust",
            eObjectType.CrushingWeapon => "crush",
            eObjectType.TwoHandedWeapon => "two-handed",
            eObjectType.PolearmWeapon => "polearm",
            eObjectType.Flexible => "flexible",
            eObjectType.Longbow => "longbow",
            eObjectType.Fired => "shortbow",
            _ => kind.ToString().ToLowerInvariant(),
        };

        /// <summary>Whether the class has a power pool: it has a stat of power, or it is a caster whose power has none (the Vampiir).</summary>
        public static bool UsesPower(ICharacterClass cls) => cls.ManaStat != eStat.UNDEFINED || cls.ClassType != eClassType.PureTank;

        /// <summary>The bonuses of the <paramref name="pieces"/> fixed pieces (armour and jewelry) of a set for a class.</summary>
        public static QuartermasterPlan.Line[][] PlanFor(ICharacterClass cls, int pieces)
        {
            // Owner 2026-11-10: the server adds Acuity to the stat of power under the same cap, so a class affected by Acuity gets
            // Acuity in place of that stat (both would waste lines).
            eProperty? mana = null;
            eProperty primary = (eProperty)cls.PrimaryStat, secondary = (eProperty)cls.SecondaryStat, tertiary = (eProperty)cls.TertiaryStat;
            if (cls.ManaStat != eStat.UNDEFINED)
            {
                eProperty manaStat = (eProperty)cls.ManaStat;
                mana = manaStat;
                if (DOL.GS.PropertyCalc.StatCalculator.IsClassAffectedByAcuityAbility(cls))
                {
                    mana = eProperty.Acuity;
                    primary = primary == manaStat ? eProperty.Acuity : primary;
                    secondary = secondary == manaStat ? eProperty.Acuity : secondary;
                    tertiary = tertiary == manaStat ? eProperty.Acuity : tertiary;
                }
            }
            var targets = QuartermasterPlan.TargetsFor(primary, secondary, tertiary, mana, UsesPower(cls));
            return QuartermasterPlan.Distribute(targets, pieces).Select(piece => piece.ToArray()).ToArray();
        }

        /// <summary>
        /// Whether a class can use an item of a template: the item is of its realm or of none, its class list (if it has one; "0"
        /// is none) names the class, and the rules of the server allow it. The class list is checked here because the rules check it
        /// only for the bots' interface, not for a player.
        /// </summary>
        public static bool ClassMayUse(GamePlayer player, DbItemTemplate template)
        {
            if (template.Realm != 0 && template.Realm != (int)player.Realm)
                return false;
            if (!string.IsNullOrWhiteSpace(template.AllowedClasses) && template.AllowedClasses.Trim() != "0" &&
                !template.AllowedClasses.Split(',').Select(id => id.Trim()).Contains(player.CharacterClass.ID.ToString()))
                return false;
            return player.HasAbilityToUseItem(template);
        }

        /// <summary>
        /// The weapon of the middle speed: of the speeds strictly between the fastest and the slowest, the one nearest to their
        /// mean. <paramref name="bySpeed"/> is the best weapon of each speed, fastest first. Null when no speed lies between them.
        /// </summary>
        public static DbItemTemplate MiddleSpeed(IReadOnlyList<DbItemTemplate> bySpeed)
        {
            if (bySpeed.Count < 3)
                return null;

            double mean = (bySpeed[0].SPD_ABS + bySpeed[^1].SPD_ABS) / 2.0;
            return bySpeed.Skip(1).Take(bySpeed.Count - 2).OrderBy(template => Math.Abs(template.SPD_ABS - mean)).First();
        }

        private static List<DbItemTemplate> Candidates(GamePlayer player, int itemType, int? objectType)
        {
            var filter = DB.Column("Level").IsEqualTo(QuartermasterPlan.SetLevel)
                .And(DB.Column("Item_Type").IsEqualTo(itemType))
                .And(DB.Column("Quality").IsGreaterOrEqualTo(99));
            if (objectType is { } kind)
                filter = filter.And(DB.Column("Object_Type").IsEqualTo(kind));
            return GameServer.Database.SelectObjects<DbItemTemplate>(filter)
                .Where(template => template.SpellID == 0 && template.ProcSpellID == 0 && template.Charges == 0 &&
                                   ClassMayUse(player, template))
                .ToList();
        }

        private static DbItemTemplate Best(List<DbItemTemplate> candidates) =>
            candidates.OrderByDescending(template => template.DPS_AF).ThenBy(template => template.Name).FirstOrDefault();

        private static DbItemTemplate BestArmor(GamePlayer player, int itemType)
        {
            foreach (int kind in ArmorKinds)
            {
                DbItemTemplate best = Best(Candidates(player, itemType, kind));
                if (best != null)
                    return best;
            }
            return null;
        }

        private static DbItemTemplate BestJewelry(GamePlayer player, int itemType) =>
            Candidates(player, itemType, null).OrderByDescending(template => template.Quality).ThenBy(template => template.Name).FirstOrDefault();

        private static DbItemUnique Make(DbItemTemplate model, IReadOnlyList<QuartermasterPlan.Line> lines)
        {
            var unique = new DbItemUnique(model)
            {
                Name = NamePrefix + model.Name, // owner 2026-11-10: a piece of the Quartermaster is told at a glance
                Quality = 100,
                Level = QuartermasterPlan.SetLevel,
                BonusLevel = QuartermasterPlan.SetLevel,
                Bonus = QuartermasterPlan.PieceBonus,
                Price = PiecePrice,
                IsTradable = false, // no trade, no consignment, no Realm Exchange
                IsDropable = true,  // a merchant buys only what can be dropped (FrontierSupplyMerchantPolicy.CanSell)
                IsPickable = false, // ... but dropped on the ground it cannot be picked up again, so it cannot be passed on that way
                CanDropAsLoot = false,
            };
            unique.Condition = unique.MaxCondition;
            unique.Durability = unique.MaxDurability;
            for (int i = 0; i < QuartermasterPlan.MaxLines; i++)
                SetLine(unique, i + 1, i < lines.Count ? lines[i] : default);
            unique.ExtraBonus = 0;
            unique.ExtraBonusType = 0;
            return unique;
        }

        private static void SetLine(DbItemTemplate item, int number, QuartermasterPlan.Line line)
        {
            int type = (int)line.Property, value = line.Value;
            switch (number)
            {
                case 1: item.Bonus1Type = type; item.Bonus1 = value; break;
                case 2: item.Bonus2Type = type; item.Bonus2 = value; break;
                case 3: item.Bonus3Type = type; item.Bonus3 = value; break;
                case 4: item.Bonus4Type = type; item.Bonus4 = value; break;
                case 5: item.Bonus5Type = type; item.Bonus5 = value; break;
                case 6: item.Bonus6Type = type; item.Bonus6 = value; break;
                case 7: item.Bonus7Type = type; item.Bonus7 = value; break;
                case 8: item.Bonus8Type = type; item.Bonus8 = value; break;
                case 9: item.Bonus9Type = type; item.Bonus9 = value; break;
                case 10: item.Bonus10Type = type; item.Bonus10 = value; break;
            }
        }

        private static void Say(GamePlayer player, string message) =>
            player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_PopupWindow);
    }
}
