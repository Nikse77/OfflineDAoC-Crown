using System;
using System.Collections.Generic;
using DOL.Database;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-19: changes the look of a weapon, a shield, a helm, a cloak or an armor piece to one of a fixed list of
    /// looks (<see cref="ArmoryReskinCatalog"/>). It works like the <see cref="WeaponReskinMaster"/>: the player hands over the
    /// item from the backpack, previews a look on a reflection and confirms. A weapon takes the looks of its own kind, a shield,
    /// a helm, a cloak and the five armor pieces every look of their category.
    ///
    /// The owner wants this master paid in bounty points one day; for now it is free, like the other reskin masters.
    /// </summary>
    public class BountyReskinMaster : WeaponReskinMaster
    {
        // Owner 2026-12-12: the embedded looks plus the owner's armor sets, whose file is read again whenever it changes.
        private static ArmoryReskinLooks s_looks;

        protected override string Greeting =>
            "I can give a weapon, a shield, a helm, a cloak or a piece of armor the look of one of the rare models I keep... free of charge, for now.\n" +
            "Hand me the item from your backpack and I will show you the looks it can take.";

        protected override string Noun => "item";

        protected override string RefusalText => "I only work on weapons, shields, helms, cloaks and armor pieces.";

        protected override string NoLooksText => "I know no other look for this item.";

        protected override bool CanReskin(DbInventoryItem item) =>
            ArmoryReskinCatalog.CategoryOf(item.Object_Type, item.Item_Type, item.Type_Damage) != null;

        protected override IReadOnlyList<WeaponReskinCatalog.Look> LooksFor(DbInventoryItem item)
        {
            string category = ArmoryReskinCatalog.CategoryOf(item.Object_Type, item.Item_Type, item.Type_Damage);
            string kind = ArmoryReskinCatalog.KindOfItem(item.Object_Type, item.Item_Type, item.Type_Damage);
            if (category == null) return Array.Empty<WeaponReskinCatalog.Look>();
            s_looks ??= new ArmoryReskinLooks(() => ArmoryReskinCatalog.Parse(ModelShowcaseCatalog.ReadResource(ArmoryReskinCatalog.LooksResource)),
                ArmoryReskinCatalog.OwnerLooksPath(GameServer.Instance?.Configuration?.RootDirectory ?? AppContext.BaseDirectory));
            return ArmoryReskinCatalog.Looks(s_looks.Current(), category, kind, item.Model);
        }
    }
}
