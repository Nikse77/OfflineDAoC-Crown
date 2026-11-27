using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-27: the level-50 autonomous bot keeps the class kit of armour and jewelry, and may change only
    /// active weapons, shields and instruments that meet the level-50 rules. The kit slots are protected in code only:
    /// no vendor, listing or exchange path may replace them. A bot that reaches 50 without the kit receives it at the
    /// first safe moment, with a visible goal, and never leaves its group for it.
    /// </summary>
    public static class Level50EquipmentPolicy
    {
        public const int RequiredLevel = 50;
        /// <summary>Minimum DPS of a level-50 active weapon; generated base weapons use this value.</summary>
        public const int WeaponDps = 165;
        public const int ItemQuality = 100;
        public const int StaffFocus = 50;
        public const string Goal = "Equipaggiamento livello 50";

        private static readonly Logger Log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly Regex KitId = new(@"^offline50_\d+_c(\d+)_s(\d+)_t(\d+)$", RegexOptions.Compiled);
        private static readonly object KitLock = new();
        private static Dictionary<(int ClassId, int Slot), DbItemTemplate> _kitTemplates;

        private static readonly eInventorySlot[] KitSlots = BotEquipment.EndgamePieceSlots
            .Select(slot => (eInventorySlot)slot).ToArray();

        private static readonly eInventorySlot[] WeaponSlots =
        [
            eInventorySlot.RightHandWeapon, eInventorySlot.LeftHandWeapon,
            eInventorySlot.TwoHandWeapon, eInventorySlot.DistanceWeapon,
        ];

        public static bool Applies(GameBot bot) =>
            bot?.IsAutonomousWorldBot == true && !bot.IsTemporaryGroupHelper && !bot.IsPlayerLedGroup &&
            bot.Level >= RequiredLevel;

        public static bool IsSafeMoment(GameBot bot) =>
            Applies(bot) && bot.IsAlive && !bot.InCombat && !bot.IsCasting && !bot.IsAttacking &&
            !bot.IsMovingOnPath && !bot.IsOnStableMasterRoute && !bot.IsOnHorse &&
            bot.Brain is not BotBrain { HasAggro: true };

        /// <summary>Runs only at a safe moment; returns true when something was equipped or the goal changed.</summary>
        public static bool Maintain(GameBot bot)
        {
            if (!IsSafeMoment(bot) || bot.Inventory == null || bot.CharacterClass == null || bot.BotSpec == null)
                return false;

            bool changed = false;
            foreach (eInventorySlot slot in KitSlots)
                changed |= EnsureKitSlot(bot, slot);

            changed |= EnsureActiveWeapons(bot);
            changed |= EnsureShield(bot);
            changed |= EnsureInstrument(bot);

            bool needsAttention = NeedsAttention(bot);
            bool goalChanged = SetGoal(bot, needsAttention);
            if (changed)
            {
                bot.RefreshItemBonuses();
                if (!UsesInstrument(bot) &&
                    bot.ActiveWeaponSlot is eActiveWeaponSlot.Standard or eActiveWeaponSlot.TwoHanded)
                    bot.SwitchWeapon(PrimaryWeaponUsesTwoHands(bot)
                        ? eActiveWeaponSlot.TwoHanded : eActiveWeaponSlot.Standard);
                if (Log.IsInfoEnabled)
                    Log.Info($"LEVEL50_EQUIPMENT bot=\"{bot.Name}\" id={bot.DatabaseID} " +
                             $"class=\"{bot.ClassName}\" goal=\"{Goal}\"");
            }
            return changed || goalChanged;
        }

        public static bool NeedsAttention(GameBot bot)
        {
            if (!Applies(bot) || bot.Inventory == null || bot.CharacterClass == null || bot.BotSpec == null)
                return false;
            foreach (eInventorySlot slot in KitSlots)
                if (!IsClassKitItem(bot, bot.Inventory.GetItem(slot), slot))
                    return true;
            return ActiveItemsMissingOrIllegal(bot);
        }

        public static bool IsKitSlot(eInventorySlot slot) => KitSlots.Contains(slot);

        public static bool IsProtectedKitItem(GameBot bot, DbInventoryItem item)
        {
            if (!Applies(bot) || item == null)
                return false;
            eInventorySlot slot = (eInventorySlot)item.Item_Type;
            return IsKitSlot(slot) && IsClassKitItem(bot, item, slot);
        }

        public static bool IsAllowedUpgrade(GameBot bot, DbInventoryItem item, eInventorySlot slot)
        {
            if (!Applies(bot))
                return true;
            if (IsKitSlot(slot))
                return false;
            if (item == null)
                return false;
            eObjectType type = (eObjectType)item.Object_Type;
            if (slot == eInventorySlot.LeftHandWeapon && RequiresMeleeOffhand(bot) &&
                type == eObjectType.Shield)
                return false;
            if (slot == eInventorySlot.LeftHandWeapon && UsesShield(bot) &&
                type != eObjectType.Shield)
                return false;
            if (slot == eInventorySlot.TwoHandWeapon && UsesInstrument(bot) &&
                type != eObjectType.Instrument)
                return false;
            if (type == eObjectType.Shield)
                return IsLegalShield(bot, item, slot);
            if (type == eObjectType.Instrument)
                return slot == eInventorySlot.TwoHandWeapon && IsLegalInstrument(bot, item);
            return WeaponSlots.Contains(slot) && IsLegalWeapon(bot, item, slot);
        }

        public static bool IsLegalWeapon(GameBot bot, DbInventoryItem item, eInventorySlot slot)
        {
            // Owner 2026-11-27: 165 is the minimum. A stronger level-50 weapon (for example 168) is legal.
            if (bot == null || item?.Template == null || item.Level != RequiredLevel ||
                item.Quality != ItemQuality || item.DPS_AF < WeaponDps)
                return false;

            eObjectType type = (eObjectType)item.Object_Type;
            if (BotRangedCombat.IsRangedWeaponType(type))
                return slot == eInventorySlot.DistanceWeapon && BotRangedCombat.CanUse(bot, item);
            if (slot == eInventorySlot.DistanceWeapon)
                return false;

            if (!BotWeaponStats.CanUseMelee(bot, item) || !BotWeaponStats.FitsConfiguredSlot(bot, item, slot))
                return false;

            if (IsFocusCaster(bot) && type == eObjectType.Staff && !HasFocus(item, StaffFocus))
                return false;
            return true;
        }

        public static bool IsLegalShield(GameBot bot, DbInventoryItem item, eInventorySlot slot)
        {
            return bot != null && item?.Template != null && slot == eInventorySlot.LeftHandWeapon &&
                   item.Level == RequiredLevel && item.Quality == ItemQuality && item.DPS_AF == WeaponDps &&
                   item.Object_Type == (int)eObjectType.Shield && item.Type_Damage == bot.BestShieldLevel &&
                   bot.HasAbilityToUseItem(item.Template);
        }

        public static bool IsLegalInstrument(GameBot bot, DbInventoryItem item)
        {
            return bot != null && item?.Template != null && item.Level == RequiredLevel &&
                   item.Quality == ItemQuality && item.Object_Type == (int)eObjectType.Instrument &&
                   item.Item_Type == Slot.TWOHAND && bot.HasAbilityToUseItem(item.Template);
        }

        public static bool IsClassKitItem(GameBot bot, DbInventoryItem item, eInventorySlot slot)
        {
            if (bot?.CharacterClass == null || item?.Template == null || !IsKitSlot(slot))
                return false;
            Match match = KitId.Match(item.Template.Id_nb ?? string.Empty);
            return match.Success && int.Parse(match.Groups[1].Value) == bot.CharacterClass.ID &&
                   int.Parse(match.Groups[2].Value) == (int)slot &&
                   item.Item_Type == (int)slot && item.Level == RequiredLevel && item.Quality == ItemQuality;
        }

        public static bool HasFocus(DbInventoryItem item, int minimum)
        {
            if (item == null)
                return false;
            if (item.ExtraBonusType == (int)eProperty.AllFocusLevels && item.ExtraBonus >= minimum)
                return true;
            return new[]
            {
                (item.Bonus1Type, item.Bonus1), (item.Bonus2Type, item.Bonus2), (item.Bonus3Type, item.Bonus3),
                (item.Bonus4Type, item.Bonus4), (item.Bonus5Type, item.Bonus5), (item.Bonus6Type, item.Bonus6),
                (item.Bonus7Type, item.Bonus7), (item.Bonus8Type, item.Bonus8), (item.Bonus9Type, item.Bonus9),
                (item.Bonus10Type, item.Bonus10),
            }.Any(line => line.Item1 == (int)eProperty.AllFocusLevels && line.Item2 >= minimum);
        }

        private static bool EnsureKitSlot(GameBot bot, eInventorySlot slot)
        {
            DbInventoryItem current = bot.Inventory.GetItem(slot);
            if (IsClassKitItem(bot, current, slot))
                return false;

            DbInventoryItem owned = bot.Inventory.AllItems.FirstOrDefault(item =>
                item != null && item.SlotPosition != (int)slot && IsClassKitItem(bot, item, slot) &&
                item.SlotPosition is >= (int)eInventorySlot.FirstBackpack and <= (int)eInventorySlot.LastVault);
            if (owned != null &&
                bot.Inventory.MoveItem((eInventorySlot)owned.SlotPosition, slot, Math.Max(1, owned.Count)))
                return true;

            DbItemTemplate template = FindKitTemplate(bot, slot);
            if (template == null)
            {
                if (Log.IsWarnEnabled)
                    Log.Warn($"No level-50 kit template for class {bot.CharacterClass.ID}, slot {slot}.");
                return false;
            }

            DbInventoryItem kit = GameInventoryItem.Create(template);
            if (kit == null)
                return false;
            if (!StowOrDiscard(bot, slot))
                return false;
            return bot.Inventory.AddItem(slot, kit);
        }

        private static bool EnsureActiveWeapons(GameBot bot)
        {
            bool changed = false;
            bool twoHands = PrimaryWeaponUsesTwoHands(bot);
            eInventorySlot primarySlot = twoHands ? eInventorySlot.TwoHandWeapon : eInventorySlot.RightHandWeapon;
            eObjectType primaryType = PrimaryWeaponType(bot, twoHands);
            if (primaryType != 0)
                changed |= EnsureWeaponSlot(bot, primarySlot, primaryType);

            if (RequiresMeleeOffhand(bot))
                changed |= EnsureWeaponSlot(bot, eInventorySlot.LeftHandWeapon, PreferredOffhandType(bot));

            DbInventoryItem distance = bot.Inventory.GetItem(eInventorySlot.DistanceWeapon);
            if (distance != null || BotRangedCombat.IsDedicatedArcher((eCharacterClass)bot.CharacterClass.ID))
                changed |= EnsureRangedSlot(bot, distance);
            return changed;
        }

        private static bool EnsureWeaponSlot(GameBot bot, eInventorySlot slot, eObjectType type)
        {
            if (type == 0)
                return false;
            DbInventoryItem current = bot.Inventory.GetItem(slot);
            if (current != null && IsLegalWeapon(bot, current, slot))
                return false;

            DbInventoryItem owned = bot.Inventory.AllItems.FirstOrDefault(item =>
                item != null && item.SlotPosition != (int)slot && IsLegalWeapon(bot, item, slot) &&
                item.SlotPosition is >= (int)eInventorySlot.FirstBackpack and <= (int)eInventorySlot.LastVault);
            if (owned != null &&
                bot.Inventory.MoveItem((eInventorySlot)owned.SlotPosition, slot, Math.Max(1, owned.Count)))
                return true;

            DbInventoryItem replacement = CreateBaseWeapon(bot, type, slot);
            if (replacement == null)
                return false;
            if (!IsLegalWeapon(bot, replacement, slot))
                return current != null && StowOrDiscard(bot, slot);
            if (!StowOrDiscard(bot, slot))
                return false;
            return bot.Inventory.AddItem(slot, replacement);
        }

        private static bool EnsureRangedSlot(GameBot bot, DbInventoryItem current)
        {
            if (current != null && IsLegalWeapon(bot, current, eInventorySlot.DistanceWeapon))
                return false;

            DbInventoryItem owned = bot.Inventory.AllItems.FirstOrDefault(item =>
                item != null && item.SlotPosition != (int)eInventorySlot.DistanceWeapon &&
                IsLegalWeapon(bot, item, eInventorySlot.DistanceWeapon) &&
                item.SlotPosition is >= (int)eInventorySlot.FirstBackpack and <= (int)eInventorySlot.LastVault);
            if (owned != null &&
                bot.Inventory.MoveItem((eInventorySlot)owned.SlotPosition, eInventorySlot.DistanceWeapon,
                    Math.Max(1, owned.Count)))
                return true;

            eObjectType type = current != null && BotRangedCombat.IsRangedWeaponType((eObjectType)current.Object_Type)
                ? (eObjectType)current.Object_Type : RealmBow(bot);
            if (type == 0)
                return false;
            DbInventoryItem replacement = CreateBaseWeapon(bot, type, eInventorySlot.DistanceWeapon);
            if (replacement == null)
                return false;
            if (!IsLegalWeapon(bot, replacement, eInventorySlot.DistanceWeapon))
                return current != null && StowOrDiscard(bot, eInventorySlot.DistanceWeapon);
            if (!StowOrDiscard(bot, eInventorySlot.DistanceWeapon))
                return false;
            return bot.Inventory.AddItem(eInventorySlot.DistanceWeapon, replacement);
        }

        private static bool EnsureShield(GameBot bot)
        {
            if (!UsesShield(bot) || bot.BestShieldLevel <= 0)
                return false;

            DbInventoryItem current = bot.Inventory.GetItem(eInventorySlot.LeftHandWeapon);
            if (current != null && IsLegalShield(bot, current, eInventorySlot.LeftHandWeapon))
                return false;

            DbInventoryItem owned = bot.Inventory.AllItems.FirstOrDefault(item =>
                item != null && item.SlotPosition != (int)eInventorySlot.LeftHandWeapon &&
                IsLegalShield(bot, item, eInventorySlot.LeftHandWeapon) &&
                item.SlotPosition is >= (int)eInventorySlot.FirstBackpack and <= (int)eInventorySlot.LastVault);
            if (owned != null &&
                bot.Inventory.MoveItem((eInventorySlot)owned.SlotPosition, eInventorySlot.LeftHandWeapon,
                    Math.Max(1, owned.Count)))
                return true;

            DbInventoryItem replacement = CreateBaseShield(bot);
            if (replacement == null)
                return false;
            if (!IsLegalShield(bot, replacement, eInventorySlot.LeftHandWeapon))
                return current != null && StowOrDiscard(bot, eInventorySlot.LeftHandWeapon);
            if (!StowOrDiscard(bot, eInventorySlot.LeftHandWeapon))
                return false;
            return bot.Inventory.AddItem(eInventorySlot.LeftHandWeapon, replacement);
        }

        private static bool EnsureInstrument(GameBot bot)
        {
            if (!UsesInstrument(bot))
                return false;

            DbInventoryItem current = bot.Inventory.GetItem(eInventorySlot.TwoHandWeapon);
            if (current != null && IsLegalInstrument(bot, current))
                return false;

            DbInventoryItem owned = bot.Inventory.AllItems.FirstOrDefault(item =>
                item != null && item.SlotPosition != (int)eInventorySlot.TwoHandWeapon &&
                IsLegalInstrument(bot, item) &&
                item.SlotPosition is >= (int)eInventorySlot.FirstBackpack and <= (int)eInventorySlot.LastVault);
            if (owned != null &&
                bot.Inventory.MoveItem((eInventorySlot)owned.SlotPosition, eInventorySlot.TwoHandWeapon,
                    Math.Max(1, owned.Count)))
                return true;

            DbInventoryItem replacement = CreateBaseInstrument(bot);
            if (replacement == null)
                return false;
            if (!IsLegalInstrument(bot, replacement))
                return current != null && StowOrDiscard(bot, eInventorySlot.TwoHandWeapon);
            if (!StowOrDiscard(bot, eInventorySlot.TwoHandWeapon))
                return false;
            return bot.Inventory.AddItem(eInventorySlot.TwoHandWeapon, replacement);
        }

        private static bool ActiveItemsMissingOrIllegal(GameBot bot)
        {
            bool twoHands = PrimaryWeaponUsesTwoHands(bot);
            eInventorySlot primarySlot = twoHands ? eInventorySlot.TwoHandWeapon : eInventorySlot.RightHandWeapon;
            eObjectType primaryType = PrimaryWeaponType(bot, twoHands);
            DbInventoryItem primary = bot.Inventory.GetItem(primarySlot);
            if (primaryType != 0 && (primary == null || !IsLegalWeapon(bot, primary, primarySlot)))
                return true;

            if (RequiresMeleeOffhand(bot))
            {
                DbInventoryItem offhand = bot.Inventory.GetItem(eInventorySlot.LeftHandWeapon);
                eObjectType offhandType = PreferredOffhandType(bot);
                if (offhandType != 0 && (offhand == null || !IsLegalWeapon(bot, offhand, eInventorySlot.LeftHandWeapon)))
                    return true;
            }

            DbInventoryItem distance = bot.Inventory.GetItem(eInventorySlot.DistanceWeapon);
            if ((distance != null || BotRangedCombat.IsDedicatedArcher((eCharacterClass)bot.CharacterClass.ID)) &&
                (distance == null || !IsLegalWeapon(bot, distance, eInventorySlot.DistanceWeapon)))
                return true;

            if (UsesShield(bot) && bot.BestShieldLevel > 0)
            {
                DbInventoryItem shield = bot.Inventory.GetItem(eInventorySlot.LeftHandWeapon);
                if (shield == null || !IsLegalShield(bot, shield, eInventorySlot.LeftHandWeapon))
                    return true;
            }

            if (UsesInstrument(bot))
            {
                DbInventoryItem instrument = bot.Inventory.GetItem(eInventorySlot.TwoHandWeapon);
                if (instrument == null || !IsLegalInstrument(bot, instrument))
                    return true;
            }
            return false;
        }

        private static bool SetGoal(GameBot bot, bool needsAttention)
        {
            if (bot.PersistentRecord == null)
                return false;
            if (needsAttention)
            {
                if (bot.PersistentRecord.CurrentGoal == Goal)
                    return false;
                // Only the goal, never Activity: the group coordinator reads Activity to recognise a party
                // holding for its members, and this errand must not hide that state.
                bot.PersistentRecord.CurrentGoal = Goal;
                bot.MarkAutonomousStateDirty();
                return true;
            }
            if (bot.PersistentRecord.CurrentGoal != Goal)
                return false;
            bot.PersistentRecord.CurrentGoal = string.Empty;
            if (bot.PersistentRecord.Activity == Goal)
                bot.PersistentRecord.Activity = string.Empty;
            bot.MarkAutonomousStateDirty();
            return true;
        }

        private static bool StowOrDiscard(GameBot bot, eInventorySlot slot)
        {
            DbInventoryItem current = bot.Inventory.GetItem(slot);
            if (current == null)
                return true;

            eInventorySlot storage = bot.Inventory.FindFirstEmptySlot(
                eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (storage != eInventorySlot.Invalid &&
                bot.Inventory.MoveItem(slot, storage, Math.Max(1, current.Count)))
                return true;

            storage = bot.Inventory.FindFirstEmptySlot(eInventorySlot.FirstVault, eInventorySlot.LastVault);
            if (storage != eInventorySlot.Invalid &&
                bot.Inventory.MoveItem(slot, storage, Math.Max(1, current.Count)))
                return true;

            if (!bot.Inventory.RemoveItem(current))
                return false;
            if (Log.IsInfoEnabled)
                Log.Info($"LEVEL50_EQUIPMENT_DISCARD bot=\"{bot.Name}\" slot={slot} item=\"{current.Name}\"");
            return true;
        }

        private static DbItemTemplate FindKitTemplate(GameBot bot, eInventorySlot slot)
        {
            if (bot.CharacterClass == null)
                return null;
            EnsureKitCache();
            _kitTemplates.TryGetValue((bot.CharacterClass.ID, (int)slot), out DbItemTemplate template);
            return template;
        }

        private static void EnsureKitCache()
        {
            lock (KitLock)
            {
                if (_kitTemplates != null)
                    return;
                _kitTemplates = new Dictionary<(int ClassId, int Slot), DbItemTemplate>();
                foreach (DbItemTemplate template in GameServer.Database.SelectObjects<DbItemTemplate>(
                             DB.Column("Id_nb").IsLike("offline50_%")))
                {
                    Match match = KitId.Match(template.Id_nb ?? string.Empty);
                    if (!match.Success)
                        continue;
                    int classId = int.Parse(match.Groups[1].Value);
                    int slot = int.Parse(match.Groups[2].Value);
                    if (slot is < 21 or > 36)
                        continue;
                    var key = (classId, slot);
                    if (!_kitTemplates.TryGetValue(key, out DbItemTemplate current) ||
                        string.CompareOrdinal(template.Id_nb, current.Id_nb) > 0)
                        _kitTemplates[key] = template;
                }
            }
        }

        private static DbInventoryItem CreateBaseWeapon(GameBot bot, eObjectType type, eInventorySlot slot)
        {
            if (type == 0)
                return null;
            bool ranged = BotRangedCombat.IsRangedWeaponType(type);
            DbItemTemplate template;
            if (ranged && type == eObjectType.Thrown)
                template = BotRangedCombat.CreateThrowingWeapon(bot.Realm, (eCharacterClass)bot.CharacterClass.ID, RequiredLevel);
            else
                template = new GeneratedUniqueItem(false, bot.Realm, (eCharacterClass)bot.CharacterClass.ID,
                    RequiredLevel, type, slot);
            return NormalizeBase(bot, template, slot, 0);
        }

        private static DbInventoryItem CreateBaseShield(GameBot bot)
        {
            DbItemTemplate template = new GeneratedUniqueItem(false, bot.Realm,
                (eCharacterClass)bot.CharacterClass.ID, RequiredLevel, eObjectType.Shield,
                eInventorySlot.LeftHandWeapon);
            DbInventoryItem item = NormalizeBase(bot, template, eInventorySlot.LeftHandWeapon, 0);
            if (item != null)
            {
                item.Type_Damage = Math.Max(1, bot.BestShieldLevel);
                // DB shields use the left-hand item type (11); Slot.SHIELD (31) is the armour location, not an item type.
                item.Item_Type = (int)eInventorySlot.LeftHandWeapon;
                item.Hand = 0;
            }
            return item;
        }

        private static DbInventoryItem CreateBaseInstrument(GameBot bot)
        {
            DbItemTemplate template = new GeneratedUniqueItem(false, bot.Realm,
                (eCharacterClass)bot.CharacterClass.ID, RequiredLevel, eObjectType.Instrument,
                eInventorySlot.TwoHandWeapon);
            DbInventoryItem item = NormalizeBase(bot, template, eInventorySlot.TwoHandWeapon, 0);
            if (item != null)
            {
                item.DPS_AF = (int)eInstrumentType.Harp;
                item.Model = BotStarterInstruments.ModelFor(eInstrumentType.Harp);
                item.Name = "Harp";
                item.Item_Type = Slot.TWOHAND;
                item.Hand = 1;
            }
            return item;
        }

        private static DbInventoryItem NormalizeBase(GameBot bot, DbItemTemplate template,
            eInventorySlot slot, int damageType)
        {
            if (template == null)
                return null;
            template.Level = RequiredLevel;
            template.LevelRequirement = RequiredLevel;
            template.Quality = ItemQuality;
            template.BonusLevel = RequiredLevel;
            template.Bonus = 35;
            template.DPS_AF = WeaponDps;
            template.SPD_ABS = Math.Max(20, template.SPD_ABS);
            template.Condition = Math.Max(template.Condition, 50_000);
            template.MaxCondition = Math.Max(template.MaxCondition, template.Condition);
            template.Durability = template.MaxCondition;
            template.MaxDurability = template.MaxCondition;
            template.Item_Type = (int)slot;
            template.Hand = slot == eInventorySlot.TwoHandWeapon ? 1 :
                slot == eInventorySlot.LeftHandWeapon ? 2 : 0;
            if (damageType != 0)
                template.Type_Damage = damageType;
            for (int i = 1; i <= 10; i++)
            {
                typeof(DbItemTemplate).GetProperty($"Bonus{i}Type")?.SetValue(template, 0);
                typeof(DbItemTemplate).GetProperty($"Bonus{i}")?.SetValue(template, 0);
            }
            template.ExtraBonusType = 0;
            template.ExtraBonus = 0;
            if (IsFocusCaster(bot) && (eObjectType)template.Object_Type == eObjectType.Staff)
            {
                template.ExtraBonusType = (int)eProperty.AllFocusLevels;
                template.ExtraBonus = StaffFocus;
            }
            template.AllowAdd = true;
            DbInventoryItem item = GameInventoryItem.Create(template);
            if (item != null)
                item.Creator = nameof(Level50EquipmentPolicy);
            return item;
        }

        private static bool PrimaryWeaponUsesTwoHands(GameBot bot)
        {
            if (bot.BotSpec == null)
                return false;
            if (UsesInstrument(bot))
                return false;
            if (bot.CharacterClass.ClassType == eClassType.ListCaster ||
                bot.CharacterClass.ID is (int)eCharacterClass.Friar or (int)eCharacterClass.Valewalker)
                return true;
            return bot.BotSpec.Is2H;
        }

        private static eObjectType PrimaryWeaponType(GameBot bot, bool twoHands) =>
            BotWeaponStats.PrimaryType(bot.BotSpec?.WeaponOneType ?? 0, bot.BotSpec?.WeaponTwoType ?? 0, twoHands);

        private static bool RequiresMeleeOffhand(GameBot bot) =>
            bot.BotSpec?.SpecType is eSpecType.DualWield or eSpecType.DualWieldAndShield or eSpecType.LeftAxe;

        private static eObjectType PreferredOffhandType(GameBot bot) =>
            bot.BotSpec?.SpecType == eSpecType.LeftAxe && bot.BotSpec.WeaponTwoType != 0
                ? bot.BotSpec.WeaponTwoType
                : bot.BotSpec?.WeaponOneType ?? 0;

        private static bool UsesShield(GameBot bot) =>
            bot.BestShieldLevel > 0 && !PrimaryWeaponUsesTwoHands(bot) &&
            !RequiresMeleeOffhand(bot) && !UsesInstrument(bot);

        private static bool UsesInstrument(GameBot bot) =>
            bot.CharacterClass?.ID is (int)eCharacterClass.Minstrel or (int)eCharacterClass.Bard;

        private static bool IsFocusCaster(GameBot bot) =>
            bot.CharacterClass?.ClassType == eClassType.ListCaster && bot.CharacterClass.IsFocusCaster;

        private static eObjectType RealmBow(GameBot bot) => bot.Realm switch
        {
            eRealm.Midgard => eObjectType.CompositeBow,
            eRealm.Hibernia => eObjectType.RecurvedBow,
            _ => eObjectType.Longbow,
        };
    }
}
