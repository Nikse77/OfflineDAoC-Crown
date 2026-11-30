using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.PropertyCalc;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots share item and realm-ability melee haste.</summary>
    [TestFixture]
    public class UT_BotPlayerMeleeSpeedParity
    {
        [Test]
        public void PlayerAndBotShareItemAndAbilityHaste()
        {
            TestPlayer player = Actor<TestPlayer>();
            TestBot bot = Actor<TestBot>();
            TestNpc npc = Actor<TestNpc>();

            foreach (GameLiving actor in new GameLiving[] { player, bot, npc })
            {
                actor.BaseBuffBonusCategory[eProperty.MeleeSpeed] = 20;
                actor.ItemBonus[eProperty.MeleeSpeed] = 15;
                actor.AbilityBonus[eProperty.MeleeSpeed] = 15;
            }

            MeleeSpeedPercentCalculator calculator = new();

            Assert.Multiple(() =>
            {
                Assert.That(calculator.CalcValue(player, eProperty.MeleeSpeed), Is.EqualTo(55));
                Assert.That(calculator.CalcValue(bot, eProperty.MeleeSpeed), Is.EqualTo(55));
                Assert.That(calculator.CalcValue(npc, eProperty.MeleeSpeed), Is.EqualTo(80));
            });
        }

        [Test]
        public void PlayerAndBotShareItemHaste()
        {
            TestPlayer player = Actor<TestPlayer>();
            TestBot bot = Actor<TestBot>();
            TestNpc npc = Actor<TestNpc>();

            foreach (GameLiving actor in new GameLiving[] { player, bot, npc })
                actor.ItemBonus[eProperty.MeleeSpeed] = 15;

            MeleeSpeedPercentCalculator calculator = new();

            Assert.Multiple(() =>
            {
                Assert.That(calculator.CalcValue(player, eProperty.MeleeSpeed), Is.EqualTo(90));
                Assert.That(calculator.CalcValue(bot, eProperty.MeleeSpeed), Is.EqualTo(90));
                Assert.That(calculator.CalcValue(npc, eProperty.MeleeSpeed), Is.EqualTo(100));
            });
        }

        [Test]
        public void PlayerAndBotShareMasteryOfArmsHaste()
        {
            TestPlayer player = Actor<TestPlayer>();
            TestBot bot = Actor<TestBot>();
            TestNpc npc = Actor<TestNpc>();

            foreach (GameLiving actor in new GameLiving[] { player, bot, npc })
                actor.AbilityBonus[eProperty.MeleeSpeed] = 15;

            MeleeSpeedPercentCalculator calculator = new();

            Assert.Multiple(() =>
            {
                Assert.That(calculator.CalcValue(player, eProperty.MeleeSpeed), Is.EqualTo(85));
                Assert.That(calculator.CalcValue(bot, eProperty.MeleeSpeed), Is.EqualTo(85));
                Assert.That(calculator.CalcValue(npc, eProperty.MeleeSpeed), Is.EqualTo(100));
            });
        }

        private sealed class TestPlayer : GamePlayer
        {
            private TestPlayer() : base(null, null) { }
            public override byte Level { get; set; }
        }

        private sealed class TestBot : GameBot
        {
            private TestBot() : base((OfflineWorldBotRecord)null) { }
            public override byte Level { get; set; }
        }

        private sealed class TestNpc : GameNPC
        {
            private TestNpc() { }
            public override byte Level { get; set; }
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
