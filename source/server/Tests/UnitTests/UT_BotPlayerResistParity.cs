using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.PropertyCalc;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots share item resists, the resist-buff cap, negative-resist halving and the constitution layer.</summary>
    [TestFixture]
    public class UT_BotPlayerResistParity
    {
        [Test]
        public void PlayerAndBotGetItemResistsWhileOrdinaryNpcDoesNot()
        {
            TestPlayer player = Actor<TestPlayer>();
            TestBot bot = Actor<TestBot>();
            TestNpc npc = Actor<TestNpc>();

            foreach (GameLiving actor in new GameLiving[] { player, bot, npc })
                actor.ItemBonus[eProperty.Resist_Body] = 30;

            ResistCalculator calculator = new();

            Assert.Multiple(() =>
            {
                Assert.That(calculator.CalcValueFromItems(player, eProperty.Resist_Body), Is.EqualTo(26));
                Assert.That(calculator.CalcValueFromItems(bot, eProperty.Resist_Body), Is.EqualTo(26));
                Assert.That(calculator.CalcValueFromItems(npc, eProperty.Resist_Body), Is.Zero);
            });
        }

        [Test]
        public void PlayerAndBotCapResistBuffsWhileOrdinaryNpcDoesNot()
        {
            TestPlayer player = Actor<TestPlayer>();
            TestBot bot = Actor<TestBot>();
            TestNpc npc = Actor<TestNpc>();

            foreach (GameLiving actor in new GameLiving[] { player, bot, npc })
                actor.BaseBuffBonusCategory[eProperty.Resist_Body] = 30;

            ResistCalculator calculator = new();

            Assert.Multiple(() =>
            {
                Assert.That(calculator.CalcValueFromBuffs(player, eProperty.Resist_Body), Is.EqualTo(24));
                Assert.That(calculator.CalcValueFromBuffs(bot, eProperty.Resist_Body), Is.EqualTo(24));
                Assert.That(calculator.CalcValueFromBuffs(npc, eProperty.Resist_Body), Is.EqualTo(30));
            });
        }

        [Test]
        public void PlayerAndBotHalveNegativeResistsWhileOrdinaryNpcDoesNot()
        {
            TestPlayer player = Actor<TestPlayer>();
            TestBot bot = Actor<TestBot>();
            TestNpc npc = Actor<TestNpc>();

            foreach (GameLiving actor in new GameLiving[] { player, bot, npc })
                actor.DebuffCategory[eProperty.Resist_Body] = 10;

            ResistCalculator calculator = new();

            Assert.Multiple(() =>
            {
                Assert.That(calculator.CalcValueFromBuffs(player, eProperty.Resist_Body), Is.EqualTo(-5));
                Assert.That(calculator.CalcValueFromBuffs(bot, eProperty.Resist_Body), Is.EqualTo(-5));
                Assert.That(calculator.CalcValueFromBuffs(npc, eProperty.Resist_Body), Is.EqualTo(-10));
            });
        }

        [Test]
        public void PlayerAndBotUseTheSameConstitutionResistLayer()
        {
            TestPlayer player = Actor<TestPlayer>();
            TestBot bot = Actor<TestBot>();
            TestNpc npc = Actor<TestNpc>();

            foreach (GameLiving actor in new GameLiving[] { player, bot, npc })
                actor.BaseBuffBonusCategory[eProperty.Constitution] = 30;

            ResistCalculator calculator = new();

            Assert.Multiple(() =>
            {
                Assert.That(calculator.CalcValue(player, eProperty.Resist_Body),
                    Is.EqualTo(calculator.CalcValue(bot, eProperty.Resist_Body)));
                Assert.That(calculator.CalcValue(npc, eProperty.Resist_Body), Is.GreaterThan(0));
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
