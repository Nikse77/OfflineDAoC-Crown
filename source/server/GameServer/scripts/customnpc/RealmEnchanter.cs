using System;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// Owner 2026-11-10: puts a proc on a weapon or a reactive effect on a piece of armour (or a shield) for one gold. The player
    /// drops the item on the Enchanter, which lists the effects it knows for that kind of item, then whispers the name of one.
    /// A weapon takes offensive procs (cast when it hits), armour takes reactive ones (cast when its wearer is struck in melee).
    /// Never a charge: only the two proc places of the item (ProcSpellID, ProcSpellID1) are used. The effects are the ones the
    /// world's own items use, and (owner 2026-11-10) the ones of its bosses; never a pet's. The first free place is filled; when both are taken the
    /// first is replaced. The item is changed in place when it is unique, otherwise it becomes a unique copy, so other pieces of
    /// the same model do not change.
    /// </summary>
    public class RealmEnchanter : GameNPC
    {
        public sealed record Effect(string Name, int SpellId, string Text);

        /// <summary>Offensive procs for weapons. Spell ids are the item-level spells (not the "proc" wrappers).</summary>
        public static readonly Effect[] WeaponEffects =
        [
            new("cold", 31136, "95 cold damage"),
            new("heat", 31138, "95 heat damage"),
            new("energy", 31137, "95 energy damage"),
            new("spirit", 31139, "95 spirit damage"),
            new("rot", 31124, "64 body damage over 20 seconds"),
            new("lifetap", 31125, "65 body damage, healing you for the same"),
            new("disease", 61028, "diseases the target for 60 seconds"),
            new("stun", 1164, "stuns the target for 9 seconds"),
            // Owner 2026-11-10: a weapon may also carry an effect on its wielder, cast when it hits (the world has weapons with
            // haste, ablative shields, heals and damage adds).
            new("haste", 31148, "25% faster attacks for 60 seconds"),
            new("heal", 31143, "heals you for 130"),
            new("ablative 100", 31100, "an ablative shield of 100"),
            new("thorns", 31156, "damages whoever hits you, 7.5 spirit damage per second"),
            new("damage add", 31101, "11.3 extra damage on your hits for 30 seconds"),
            new("endurance", 31146, "restores 20 endurance"),
            new("regeneration", 31122, "regenerates your health"),
            new("renewal", 31144, "heals you for 118 over 20 seconds"),
            // Owner 2026-11-10: the effects of the world's bosses too (damage up to 355), weapons only.
            new("boss heat 150", 31219, "150 heat damage"),
            new("boss heat 200", 31206, "200 heat damage"),
            new("boss matter 200", 31215, "200 matter damage"),
            new("boss cold area 175", 25668, "175 cold damage to everyone around the target"),
            new("boss cold area 190", 31506, "190 cold damage to everyone around the target"),
            new("boss ice blast", 61056, "150 cold damage to everyone around the target"),
            new("boss scorcher", 61058, "120 heat damage"),
            new("boss hugin", 31231, "200 cold damage and weaker cold resistance for 60 seconds"),
            new("boss lifetap 145", 25664, "145 spirit damage to everyone around the target, healing you"),
            new("boss lifetap 150", 31211, "150 cold damage, healing you"),
            new("boss lifetap 200", 25662, "200 spirit damage, healing you"),
            new("boss lifetap 300", 61040, "300 spirit damage, healing you"),
            new("boss lifetap 355", 25666, "355 spirit damage to everyone around the target, healing you"),
            new("boss rot 60", 65152, "60 damage every 4 seconds for 24 seconds"),
            new("boss rot 87", 31225, "87 damage every 4 seconds for 24 seconds"),
        ];

        /// <summary>Reactive procs for armour and shields.</summary>
        public static readonly Effect[] ArmorEffects =
        [
            new("ablative 50", 31233, "an ablative shield of 50"),
            new("ablative 100", 31100, "an ablative shield of 100"),
            new("ablative 200", 31147, "an ablative shield of 200"),
            new("heal", 31143, "heals you for 130"),
            new("thorns", 31156, "damages whoever hits you, 7.5 spirit damage per second"),
            new("haste", 31148, "25% faster attacks for 60 seconds"),
            new("regeneration", 31122, "regenerates your health"),
            new("renewal", 31144, "heals you for 118 over 20 seconds"),
            new("boss scorcher", 61059, "80 heat damage to everyone around the attacker"),
        ];

        private const string ItemKey = "RealmEnchanter.item";

        public static long Price => Money.GetMoney(0, 0, 1, 0, 0);

        public enum Kind { None, Weapon, Armor }

        public static Kind KindOf(int objectType) => objectType switch
        {
            >= (int)eObjectType._FirstWeapon and <= (int)eObjectType._LastWeapon => Kind.Weapon,
            >= (int)eObjectType.Cloth and <= (int)eObjectType._LastArmor => Kind.Armor,
            (int)eObjectType.Shield => Kind.Armor,
            _ => Kind.None,
        };

        /// <summary>An effect taken from a boss: its name starts with "boss".</summary>
        public static bool IsBoss(Effect effect) => effect.Name.StartsWith("boss ", StringComparison.Ordinal);

        public static Effect[] EffectsFor(Kind kind) => kind == Kind.Weapon ? WeaponEffects : kind == Kind.Armor ? ArmorEffects : [];

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            TurnTo(player, 500);
            Say(player, "Give me a weapon, a piece of armor or a shield and I will set an effect on it, one gold each.\n\n" +
                        "A weapon takes an effect that strikes when it hits; armor and shields take one that answers when you are struck. " +
                        "An item holds two; with both taken, the new one replaces the first.\n\n" +
                        "Put the item in your backpack, then drop it on me.");
            return true;
        }

        public override bool ReceiveItem(GameLiving source, DbInventoryItem item)
        {
            if (source is not GamePlayer player || item == null)
                return false;

            Kind kind = KindOf(item.Object_Type);
            if (kind == Kind.None)
            {
                Say(player, "I can only work on weapons, armor and shields.");
                return false;
            }

            if (item.Count != 1 || item.SlotPosition < (int)eInventorySlot.FirstBackpack || item.SlotPosition > (int)eInventorySlot.LastBackpack)
            {
                Say(player, "Keep it in your backpack, one item at a time, and drop it on me again.");
                return false;
            }

            player.TempProperties.SetProperty(ItemKey, new WeakRef(item));
            Effect[] effects = EffectsFor(kind);
            string list = string.Join("\n", effects.Where(effect => !IsBoss(effect)).Select(effect => $"[{effect.Name}] - {effect.Text}"));
            string boss = string.Join("\n", effects.Where(IsBoss).Select(effect => $"[{effect.Name}] - {effect.Text}"));
            Say(player, $"{item.Name}: which effect?\n\n{list}" +
                        (boss.Length > 0 ? $"\n\nBOSS EFFECTS - the strikes of the world's bosses, far stronger than the ones above:\n{boss}" : string.Empty) +
                        "\n\n[remove] - clears both places, free.");
            return true;
        }

        public override bool WhisperReceive(GameLiving source, string str)
        {
            if (!base.WhisperReceive(source, str) || source is not GamePlayer player)
                return false;

            TurnTo(player.X, player.Y);
            DbInventoryItem item = RememberedItem(player);
            if (item == null)
            {
                Say(player, "Drop the item on me first.");
                return false;
            }

            Kind kind = KindOf(item.Object_Type);
            string text = (str ?? string.Empty).Trim().ToLowerInvariant();
            if (text == "remove")
                return Apply(player, item, null, free: true);

            Effect effect = EffectsFor(kind).FirstOrDefault(candidate => candidate.Name == text);
            if (effect == null)
            {
                Say(player, "I do not know that effect.");
                return false;
            }

            return Apply(player, item, effect, free: false);
        }

        private static DbInventoryItem RememberedItem(GamePlayer player)
        {
            var weak = player.TempProperties.GetProperty<WeakReference>(ItemKey, null);
            if (weak?.Target is not DbInventoryItem item || item.OwnerID != player.InternalID)
                return null;
            if (item.SlotPosition < (int)eInventorySlot.FirstBackpack || item.SlotPosition > (int)eInventorySlot.LastBackpack)
                return null;
            return player.Inventory.GetItem((eInventorySlot)item.SlotPosition) == item ? item : null;
        }

        /// <summary>Which place the new effect takes: the first free one, else the first.</summary>
        public static int PlaceFor(int proc, int proc1) => proc == 0 ? 0 : proc1 == 0 ? 1 : 0;

        private bool Apply(GamePlayer player, DbInventoryItem item, Effect effect, bool free)
        {
            if (effect != null && (item.ProcSpellID == effect.SpellId || item.ProcSpellID1 == effect.SpellId))
            {
                Say(player, "It already has that effect.");
                return false;
            }

            if (!free && !player.RemoveMoney(Price))
            {
                Say(player, "That costs one gold, and you do not have it.");
                return false;
            }

            int proc = item.ProcSpellID, proc1 = item.ProcSpellID1;
            if (effect == null)
                proc = proc1 = 0;
            else if (PlaceFor(proc, proc1) == 0)
                proc = effect.SpellId;
            else
                proc1 = effect.SpellId;

            if (item.Template is DbItemUnique unique)
            {
                unique.ProcSpellID = proc;
                unique.ProcSpellID1 = proc1;
                GameServer.Database.SaveObject(unique);
                player.Out.SendInventorySlotsUpdate([(eInventorySlot)item.SlotPosition]);
            }
            else
            {
                // A model shared with other pieces: the player gets a unique copy of this one.
                eInventorySlot slot = (eInventorySlot)item.SlotPosition;
                var copy = new DbItemUnique(item.Template) { ProcSpellID = proc, ProcSpellID1 = proc1 };
                DbInventoryItem replacement = GameInventoryItem.Create(copy as DbItemTemplate);
                replacement.Condition = item.Condition;
                replacement.Durability = item.Durability;
                replacement.Color = item.Color;
                replacement.Emblem = item.Emblem;
                replacement.Extension = item.Extension;
                replacement.SalvageExtension = item.SalvageExtension;
                replacement.Creator = item.Creator;
                replacement.IsCrafted = item.IsCrafted;
                if (!player.Inventory.RemoveItem(item) || !player.Inventory.AddItem(slot, replacement))
                {
                    if (!free)
                        player.AddMoney(Price);
                    Say(player, "Something went wrong; take your item back.");
                    return false;
                }
                player.TempProperties.SetProperty(ItemKey, new WeakRef(replacement));
            }

            if (!free)
                player.Out.SendUpdateMoney();
            Say(player, effect == null ? "Cleared." : IsBoss(effect) ? $"Done, a boss effect: {effect.Text}." : $"Done: {effect.Text}.");
            return true;
        }

        private static void Say(GamePlayer player, string message) =>
            player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_PopupWindow);
    }
}
