using System.Collections.Concurrent;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-19: sells, for bounty points, the weapons, shields, staffs, bows and instruments made for each class
    /// (<c>bp_class_kind</c>, written by <c>tools/claude-version/add_bounty_arms.py</c>). Each player is offered the list of
    /// their own class only (<see cref="ListIdFor"/>), so a Cleric does not scroll through the arms of forty classes. Every item
    /// costs 0 bounty points for now: the price is the <c>Price</c> of the item, so charging one day is a change of data.
    /// </summary>
    public class BountyArmsMaster : GameBountyMerchant
    {
        private static readonly ConcurrentDictionary<int, MerchantTradeItems> s_lists = new();

        /// <summary>The item list (<c>MerchantItem.ItemListID</c>) of a class.</summary>
        public static string ListIdFor(int characterClassId) => "bounty_arms_" + characterClassId;

        /// <summary>Whether an item template is one of the arms this master sells (their ids start with this).</summary>
        public const string ArmsPrefix = "bp_";

        public static bool IsOneOfMyArms(string itemId) => itemId != null && itemId.StartsWith(ArmsPrefix, System.StringComparison.Ordinal);

        /// <summary>
        /// Owner 2026-11-19: the arms cannot be dropped, traded or sold to a merchant (their price is 0), so the way to be rid of one
        /// is to hand it back to the master, who takes it for nothing. When the arms cost bounty points the master will give them back.
        /// </summary>
        public override bool ReceiveItem(GameLiving source, DbInventoryItem item)
        {
            if (source is GamePlayer player && item != null && IsOneOfMyArms(item.Id_nb))
            {
                if (!player.Inventory.RemoveItem(item))
                    return false;
                player.Out.SendMessage($"{GetName(0, true)} takes {item.GetName(0, false)} back.", eChatType.CT_Merchant, eChatLoc.CL_SystemWindow);
                return true;
            }

            return base.ReceiveItem(source, item);
        }

        protected override MerchantTradeItems ItemsFor(GamePlayer player) =>
            player?.CharacterClass == null ? null : s_lists.GetOrAdd(player.CharacterClass.ID, id => new MerchantTradeItems(ListIdFor(id)));
    }
}
