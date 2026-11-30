using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.PropertyCalc;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots share the per-slot armor factor and absorb rules.</summary>
    [TestFixture]
    public class UT_BotPlayerArmorFactorParity
    {
        [Test]
        public void GamebotUsesThePlayerArmorFactorFormulaWhileNpcKeepsTheNpcFormula()
        {
            TestPlayer player = Actor<TestPlayer>();
            TestBot bot = Actor<TestBot>();
            TestNpc npc = Actor<TestNpc>();

            foreach (GameLiving actor in new GameLiving[] { player, bot, npc })
            {
                actor.SpecBuffBonusCategory[eProperty.ArmorFactor] = 30;
                actor.ItemBonus[eProperty.ArmorFactor] = 20;
                actor.OtherBonus[eProperty.ArmorFactor] = 5;
            }

            ArmorFactorCalculator calculator = new();

            Assert.Multiple(() =>
            {
                Assert.That(calculator.CalcValue(player, eProperty.ArmorFactor), Is.EqualTo(55));
                Assert.That(calculator.CalcValue(bot, eProperty.ArmorFactor), Is.EqualTo(55));
                Assert.That(calculator.CalcValue(npc, eProperty.ArmorFactor), Is.EqualTo(816));
            });
        }

        [Test]
        public void PlayerAndBotShareItemArmorFactorAndAbsorb()
        {
            TestPlayer player = Actor<TestPlayer>();
            TestBot bot = Actor<TestBot>();
            BotInventory inventory = ArmorInventory();
            player.Inventory = inventory;
            bot.Inventory = inventory;

            Assert.Multiple(() =>
            {
                Assert.That(player.GetArmorAF(eArmorSlot.TORSO), Is.EqualTo(100).Within(0.001));
                Assert.That(bot.GetArmorAF(eArmorSlot.TORSO), Is.EqualTo(100).Within(0.001));
                Assert.That(player.GetArmorAbsorb(eArmorSlot.TORSO), Is.EqualTo(0.10).Within(0.001));
                Assert.That(bot.GetArmorAbsorb(eArmorSlot.TORSO), Is.EqualTo(0.10).Within(0.001));
            });
        }

        private static BotInventory ArmorInventory()
        {
            BotInventory inventory = new();
            DbInventoryItem item = GameInventoryItem.Create(new DbItemTemplate
            {
                Id_nb = "test_armor",
                Name = "test armor",
                Object_Type = (int)eObjectType.Leather,
                Item_Type = (int)eInventorySlot.TorsoArmor,
                DPS_AF = 100,
                SPD_ABS = 10,
                Quality = 100,
                Level = 50,
                Condition = 50000,
                MaxCondition = 50000,
            });
            inventory.AddItem(eInventorySlot.TorsoArmor, item);
            return inventory;
        }

        private sealed class TestPlayer : GamePlayer
        {
            private TestPlayer() : base(null, null) { }
            public override byte Level { get; set; }
            public override int GetModified(eProperty property) => 0;
        }

        private sealed class TestBot : GameBot
        {
            private TestBot() : base((OfflineWorldBotRecord)null) { }
            public override byte Level { get; set; }
            public override int GetModified(eProperty property) => 0;
        }

        private sealed class TestNpc : GameNPC
        {
            private TestNpc() { }
            public override byte Level { get; set; }
            public override int GetModified(eProperty property) => 0;
        }

        private static T Actor<T>() where T : GameLiving
        {
            T actor = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
            Field(typeof(GameLiving), actor, "<BaseBuffBonusCategory>k__BackingField", new PropertyIndexer());
            Field(typeof(GameLiving), actor, "<SpecBuffBonusCategory>k__BackingField", new PropertyIndexer());
            Field(typeof(GameLiving), actor, "<ItemBonus>k__BackingField", new PropertyIndexer());
            Field(typeof(GameLiving), actor, "<AbilityBonus>k__BackingField", new PropertyIndexer());
            Field(typeof(GameLiving), actor, "<OtherBonus>k__BackingField", new PropertyIndexer());
            Field(typeof(GameLiving), actor, "<DebuffCategory>k__BackingField", new PropertyIndexer());
            Field(typeof(GameLiving), actor, "<SpecDebuffCategory>k__BackingField", new PropertyIndexer());
            actor.Level = 50;
            return actor;
        }

        private static void Field(Type type, object target, string name, object value) =>
            type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
    }
}
