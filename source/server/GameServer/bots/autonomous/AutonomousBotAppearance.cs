using System.Collections.Generic;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.Scripts.Midwinter;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-05: presentation-only headwear for bots, companions and NPCs, like the fixed bot cloak.
    /// Owner 2026-12-06: a companion also shows the realm tiara when no hat or hood takes the head.
    /// The item, its model and its statistics are never changed; only the model sent to the client is replaced.
    /// </summary>
    public static class AutonomousBotAppearance
    {
        /// <summary>
        /// Owner 2026-12-12: the Yule hats follow the Midwinter season (8 December - 6 January); the whole event can be
        /// disabled with the server property disable_winter_event. No separate helmet switch is kept.
        /// </summary>
        public static bool YuleHelmets => MidwinterCalendar.InSeason;

        public const int YuleHatAlbion = 4813;
        public const int YuleHatHibernia = 4815;
        public const int YuleHatMidgard = 4814;

        public const int WizardHatAlbion = 1278;
        public const int WizardHatHibernia = 1279;
        public const int WizardHatMidgard = 1280;

        // Owner 2026-12-05: all pure cloth casters. A companion caster always wears its realm's wizard hat
        // when the Yule setting is off; a healer companion wears the cloak hood up instead.
        private static readonly HashSet<eCharacterClass> ClothCasters =
        [
            eCharacterClass.Cabalist, eCharacterClass.Heretic, eCharacterClass.Necromancer,
            eCharacterClass.Sorcerer, eCharacterClass.Theurgist, eCharacterClass.Wizard,
            eCharacterClass.Bonedancer, eCharacterClass.Runemaster, eCharacterClass.Spiritmaster,
            eCharacterClass.Warlock,
            eCharacterClass.Animist, eCharacterClass.Bainshee, eCharacterClass.Eldritch,
            eCharacterClass.Enchanter, eCharacterClass.Mentalist,
        ];

        private static readonly HashSet<eCharacterClass> Healers =
        [
            eCharacterClass.Cleric, eCharacterClass.Friar, eCharacterClass.Druid,
            eCharacterClass.Warden, eCharacterClass.Healer, eCharacterClass.Shaman, eCharacterClass.Bard,
        ];

        public static bool IsClothCaster(eCharacterClass characterClass) => ClothCasters.Contains(characterClass);
        public static bool IsHealer(eCharacterClass characterClass) => Healers.Contains(characterClass);

        public static bool TryYuleHat(eRealm realm, out ushort model)
        {
            switch (realm)
            {
                case eRealm.Albion: model = YuleHatAlbion; return true;
                case eRealm.Hibernia: model = YuleHatHibernia; return true;
                case eRealm.Midgard: model = YuleHatMidgard; return true;
                default: model = 0; return false;
            }
        }

        public static bool TryWizardHat(eRealm realm, out ushort model)
        {
            switch (realm)
            {
                case eRealm.Albion: model = WizardHatAlbion; return true;
                case eRealm.Hibernia: model = WizardHatHibernia; return true;
                case eRealm.Midgard: model = WizardHatMidgard; return true;
                default: model = 0; return false;
            }
        }

        /// <summary>
        /// Pure: the helmet model sent to the client. Players and reskin previews are never changed. A companion
        /// shows the Yule hat, then its wizard hat, keeps the worn helmet under a healer's cloak hood, and
        /// otherwise shows the realm tiara.
        /// </summary>
        public static ushort ShownHelmetModel(bool yuleEnabled, eRealm realm, bool isPlayer, bool isCompanion,
            eCharacterClass characterClass, ushort itemModel, bool isPreview = false, bool hasCloak = true)
        {
            if (isPlayer || isPreview)
                return itemModel;
            if (yuleEnabled && TryYuleHat(realm, out ushort yule))
                return yule;
            if (!yuleEnabled && isCompanion && IsClothCaster(characterClass) &&
                TryWizardHat(realm, out ushort wizard))
                return wizard;
            return CompanionArmorAppearance.TryTiara(yuleEnabled, isCompanion, realm, characterClass,
                hasCloak, out ushort tiara)
                ? tiara
                : itemModel;
        }

        /// <summary>Pure: the Yule hat replaces the helmet model, so the item's own color must not tint it.
        /// Owner 2026-12-06: only the Yule hat here; a companion's wizard hat keeps the helmet color. A reskin
        /// preview keeps the colour of the look it is showing. The realm tiara drops its colour in
        /// <see cref="AutonomousBotGuilds.Texture"/>.</summary>
        public static bool HidesHelmetColor(bool yuleEnabled, eRealm realm, bool isPlayer, bool isPreview = false) =>
            !isPreview && yuleEnabled && !isPlayer && TryYuleHat(realm, out _);

        /// <summary>Pure: a healer companion's cloak hood is shown up when the Yule setting is off.</summary>
        public static bool CloakHoodUp(bool current, bool yuleEnabled, bool isCompanion,
            eCharacterClass characterClass, bool hasCloak) =>
            current || (!yuleEnabled && isCompanion && hasCloak && IsHealer(characterClass));

        /// <summary>The helmet model for a living; only a worn helmet item is ever replaced.</summary>
        public static ushort ShownHelmetModel(GameLiving living, DbInventoryItem item)
        {
            if (item == null || item.SlotPosition != (int)eInventorySlot.HeadArmor)
                return (ushort)(item?.Model ?? 0);
            // A preview has no brain and no realm; it must return before reading any living state.
            if (living is GamePlayer || living is DisplayModel)
                return (ushort)(item.Model & 0x1FFF);

            eCharacterClass characterClass = living is GameBot bot ? (eCharacterClass)bot.ClassId : eCharacterClass.Unknown;
            return ShownHelmetModel(YuleHelmets, living.Realm, false,
                CompanionBringAFriend.IsCompanion(living), characterClass, (ushort)(item.Model & 0x1FFF),
                hasCloak: CompanionArmorAppearance.HasCloak(living));
        }

        /// <summary>Whether a worn helmet's own color must be dropped because the Yule hat is shown.</summary>
        public static bool HidesHelmetColor(GameLiving living, DbInventoryItem item)
        {
            if (item == null || item.SlotPosition != (int)eInventorySlot.HeadArmor || living == null ||
                living is GamePlayer || living is DisplayModel)
                return false;

            return HidesHelmetColor(YuleHelmets, living.Realm, isPlayer: false);
        }

        /// <summary>Whether the equipment packet must show the cloak hood up, without changing the living.</summary>
        public static bool CloakHoodUp(GameLiving living)
        {
            if (living == null)
                return false;
            bool hasCloak = living.Inventory?.GetItem(eInventorySlot.Cloak) != null;
            eCharacterClass characterClass = living is GameBot bot ? (eCharacterClass)bot.ClassId : eCharacterClass.Unknown;
            return CloakHoodUp(living.IsCloakHoodUp, YuleHelmets, CompanionBringAFriend.IsCompanion(living),
                characterClass, hasCloak);
        }

        /// <summary>The extension to send with the shown helmet: the Yule hat, the wizard hat and the tiara use 0.
        /// An armor piece keeps the extension of the item it replaces, like the Bounty Reskin Master.</summary>
        public static byte VisibleExtension(GameLiving living, DbInventoryItem item)
        {
            if (item == null)
                return 0;
            if (RealmCrownAppearance.RoyalModelShown(living, item) != 0)
                return RealmCrownAppearance.RoyalExtension(item.SlotPosition);
            if (CompanionArmorAppearance.TiaraShown(living, item))
                return 0;
            if (item.SlotPosition == (int)eInventorySlot.HeadArmor &&
                ShownHelmetModel(living, item) != (ushort)(item.Model & 0x1FFF))
                return 0;
            return HelmetAppearanceCompatibility.VisibleExtension(item.SlotPosition, item.Model, item.Extension);
        }
    }
}
