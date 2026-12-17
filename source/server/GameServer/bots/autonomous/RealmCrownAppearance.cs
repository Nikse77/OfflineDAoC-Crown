using DOL.Database;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-12-06: the King's royal set is presentation-only. The worn items are never changed:
    /// the packet writer replaces their model, drops their colour and emblem, and hides their effect.
    /// Empty slots stay empty; the rule only replaces an item that is already worn.
    /// </summary>
    public static class RealmCrownAppearance
    {
        /// <summary>The body pieces are built on the Plate 1 mesh; the crown is a helmet and uses 0.</summary>
        public const byte PlateExtension = 1;

        /// <summary>The torso model of the realm's royal armor: gold set for a King, silver set with a High King.
        /// Legs, arms, hands and feet follow in that order. Owner 2026-12-17: Midgard and Hibernia use their own sets.</summary>
        private static int RoyalTorso(eRealm realm, bool highKingPresent) => (realm, highKingPresent) switch
        {
            (eRealm.Midgard, false) => 4934,
            (eRealm.Midgard, true) => 4939,
            (eRealm.Hibernia, false) => 4944,
            (eRealm.Hibernia, true) => 4949,
            (_, false) => 4842,
            _ => 4847,
        };

        public static int RoyalModel(eRealm realm, int slot, bool highKingPresent)
        {
            if (!IsPlayerRealm(realm))
                return 0;

            if (slot == Slot.HELM)
            {
                if (highKingPresent)
                    return realm switch
                    {
                        eRealm.Hibernia => 4840,
                        eRealm.Midgard => 4841,
                        _ => 4839,
                    };

                return realm switch
                {
                    eRealm.Hibernia => 4837,
                    eRealm.Midgard => 4838,
                    _ => 4836,
                };
            }

            int offset = slot switch
            {
                Slot.TORSO => 0,
                Slot.LEGS => 1,
                Slot.ARMS => 2,
                Slot.HANDS => 3,
                Slot.FEET => 4,
                _ => -1,
            };
            return offset < 0 ? 0 : RoyalTorso(realm, highKingPresent) + offset;
        }

        public static bool IsRoyalSlot(int slot) =>
            slot is Slot.HELM or Slot.TORSO or Slot.LEGS or Slot.ARMS or Slot.HANDS or Slot.FEET;

        /// <summary>The royal model for an item worn by a King, or 0 when the item is left as it is.</summary>
        public static int RoyalModelShown(GameLiving living, DbInventoryItem item)
        {
            if (item == null || living is not GameBot bot || !IsRoyalSlot(item.SlotPosition))
                return 0;
            if (!RealmCrownTracker.IsKing(bot))
                return 0;

            return RoyalModel(bot.Realm, item.SlotPosition, RealmCrownTracker.HasHighKing(bot.Realm));
        }

        public static byte RoyalExtension(int slot) => slot == Slot.HELM ? (byte)0 : PlateExtension;

        /// <summary>The extension to send: the crown's, the companion tiara's, or the item's own.</summary>
        public static byte ExtensionShown(GameLiving living, DbInventoryItem item, byte current) =>
            RoyalModelShown(living, item) != 0
                ? RoyalExtension(item.SlotPosition)
                : CompanionArmorAppearance.ExtensionShown(living, item, current);

        /// <summary>A King's crown is always visible, even when the worn helmet is hidden.</summary>
        public static bool IsHelmHidden(GameLiving living) =>
            living != null && living.IsHelmInvisible &&
            !(living is GameBot bot && RealmCrownTracker.IsKing(bot));

        private static bool IsPlayerRealm(eRealm realm) =>
            realm is eRealm.Albion or eRealm.Midgard or eRealm.Hibernia;
    }
}
