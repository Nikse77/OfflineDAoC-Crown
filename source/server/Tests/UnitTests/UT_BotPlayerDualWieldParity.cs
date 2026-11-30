using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots classify dual-wield attacks the same way.</summary>
    [TestFixture]
    public class UT_BotPlayerDualWieldParity
    {
        [Test]
        public void PlayerAndBotDualWieldWhileNpcDoesNot()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            DbInventoryItem main = Weapon(eObjectType.Sword, Slot.RIGHTHAND, Slot.RIGHTHAND);
            DbInventoryItem left = Weapon(eObjectType.Sword, Slot.LEFTHAND, Slot.LEFTHAND);

            Assert.Multiple(() =>
            {
                Assert.That(WeaponAction.IsDualWieldAttack(main, left, player), Is.True);
                Assert.That(WeaponAction.IsDualWieldAttack(main, left, bot), Is.True);
                Assert.That(WeaponAction.IsDualWieldAttack(main, left, npc), Is.False);
            });
        }

        [Test]
        public void ShieldAndTwoHandedWeaponsAreNotDualWieldForPlayersOrBots()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));

            DbInventoryItem main = Weapon(eObjectType.Sword, Slot.RIGHTHAND, Slot.RIGHTHAND);
            DbInventoryItem shield = Weapon(eObjectType.Shield, Slot.LEFTHAND, Slot.LEFTHAND);
            DbInventoryItem twoHand = Weapon(eObjectType.Sword, Slot.TWOHAND, Slot.TWOHAND);

            Assert.Multiple(() =>
            {
                Assert.That(WeaponAction.IsDualWieldAttack(main, shield, player), Is.False);
                Assert.That(WeaponAction.IsDualWieldAttack(main, shield, bot), Is.False);
                Assert.That(WeaponAction.IsDualWieldAttack(twoHand, null, player), Is.False);
                Assert.That(WeaponAction.IsDualWieldAttack(twoHand, null, bot), Is.False);
            });
        }

        private static DbInventoryItem Weapon(eObjectType objectType, int itemType, int slotPosition)
        {
            DbInventoryItem item = GameInventoryItem.Create(new DbItemTemplate
            {
                Id_nb = "test_weapon",
                Name = "test weapon",
                Object_Type = (int)objectType,
                Item_Type = itemType,
                Level = 50,
                DPS_AF = 100,
                SPD_ABS = 35,
            });
            item.Item_Type = itemType;
            item.SlotPosition = slotPosition;
            return item;
        }
    }
}
