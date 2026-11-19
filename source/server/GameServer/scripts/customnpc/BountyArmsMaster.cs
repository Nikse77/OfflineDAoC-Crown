using System.Collections.Concurrent;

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

        protected override MerchantTradeItems ItemsFor(GamePlayer player) =>
            player?.CharacterClass == null ? null : s_lists.GetOrAdd(player.CharacterClass.ID, id => new MerchantTradeItems(ListIdFor(id)));
    }
}
