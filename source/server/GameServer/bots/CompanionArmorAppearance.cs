using DOL.Database;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-06: the Bounty Reskin armor looks worn by temporary companions, and their realm tiara.
    /// Presentation only: the packet writer replaces the model and sends no colour; the worn item, its
    /// statistics and the inventory are never changed. Players, autonomous gamebots and reskin previews are excluded.
    /// </summary>
    public static class CompanionArmorAppearance
    {
        public const ushort TiaraAlbion = 1290;
        public const ushort TiaraMidgard = 1291;
        public const ushort TiaraHibernia = 1292;

        /// <summary>The torso model of each set; legs, arms, hands and feet follow in that order.</summary>
        private const ushort SilverTorso = 4847;
        private const ushort RoyalChainTorso = 4852;
        private const ushort RoyalLeatherTorso = 4857;
        private const ushort RegalMageClothTorso = 4862;

        /// <summary>The model of a companion armor piece, or 0 when the slot or material has no new look.</summary>
        public static ushort ModelFor(eObjectType armorType, int slot)
        {
            ushort torso = armorType switch
            {
                eObjectType.Plate => SilverTorso,
                eObjectType.Chain or eObjectType.Reinforced or eObjectType.Scale => RoyalChainTorso,
                eObjectType.Leather or eObjectType.Studded => RoyalLeatherTorso,
                eObjectType.Cloth => RegalMageClothTorso,
                _ => 0,
            };
            if (torso == 0)
                return 0;

            // Each set is listed torso, legs, arms, hands, feet.
            int offset = slot switch
            {
                Slot.TORSO => 0,
                Slot.LEGS => 1,
                Slot.ARMS => 2,
                Slot.HANDS => 3,
                Slot.FEET => 4,
                _ => -1,
            };
            return offset < 0 ? (ushort)0 : (ushort)(torso + offset);
        }

        /// <summary>The new armor model this temporary companion shows, or 0 when the item keeps its own.</summary>
        public static ushort ModelShown(GameLiving living, DbInventoryItem item)
        {
            if (item == null || !CompanionBringAFriend.IsCompanion(living))
                return 0;
            return ModelFor((eObjectType)item.Object_Type, item.SlotPosition);
        }

        /// <summary>The tiara model of the companion's realm, or 0 for no realm.</summary>
        public static ushort TiaraModel(eRealm realm) => realm switch
        {
            eRealm.Albion => TiaraAlbion,
            eRealm.Midgard => TiaraMidgard,
            eRealm.Hibernia => TiaraHibernia,
            _ => 0,
        };

        /// <summary>
        /// Pure: a companion shows the realm tiara only when the Yule hat is off and neither the
        /// cloth caster's wizard hat nor a healer's cloak hood takes the head.
        /// </summary>
        public static bool TryTiara(bool yuleEnabled, bool isCompanion, eRealm realm,
            eCharacterClass characterClass, bool hasCloak, out ushort model)
        {
            model = 0;
            if (yuleEnabled || !isCompanion)
                return false;
            if (AutonomousBotAppearance.IsClothCaster(characterClass))
                return false;
            if (AutonomousBotAppearance.IsHealer(characterClass) && hasCloak)
                return false;
            model = TiaraModel(realm);
            return model != 0;
        }

        /// <summary>Whether this companion helmet shows the realm tiara instead of its own model.</summary>
        public static bool TiaraShown(GameLiving living, DbInventoryItem item)
        {
            if (item == null || item.SlotPosition != Slot.HELM || !CompanionBringAFriend.IsCompanion(living))
                return false;
            eCharacterClass characterClass = living is GameBot bot ? (eCharacterClass)bot.ClassId : eCharacterClass.Unknown;
            return TryTiara(AutonomousBotAppearance.YuleHelmets, true, living.Realm, characterClass,
                HasCloak(living), out _);
        }

        /// <summary>
        /// Presentation only: the armor pieces keep the extension of the worn item, like the Bounty Reskin Master;
        /// the tiara uses 0 so a helmet's face-hiding variant never applies to it.
        /// </summary>
        public static byte ExtensionShown(GameLiving living, DbInventoryItem item, byte current) =>
            TiaraShown(living, item) ? (byte)0 : current;

        /// <summary>Whether the living wears a cloak; a healer with one shows the cloak hood instead of the tiara.</summary>
        public static bool HasCloak(GameLiving living) =>
            living?.Inventory?.GetItem(eInventorySlot.Cloak) != null;
    }
}
