using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.PropertyCalc;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots share the Arcane Syphon item bonus.</summary>
    [TestFixture]
    public class UT_BotPlayerArcaneSyphonParity
    {
        [Test]
        public void PlayerAndBotUseArcaneSyphonWhileNpcDoesNot()
        {
            TestPlayer player = Actor<TestPlayer>();
            TestBot bot = Actor<TestBot>();
            TestNpc npc = Actor<TestNpc>();

            foreach (GameLiving actor in new GameLiving[] { player, bot, npc })
                actor.ItemBonus[eProperty.ArcaneSyphon] = 30;

            ArcaneSyphonCalculator calculator = new();

            Assert.Multiple(() =>
            {
                Assert.That(calculator.CalcValue(player, eProperty.ArcaneSyphon), Is.EqualTo(25));
                Assert.That(calculator.CalcValue(bot, eProperty.ArcaneSyphon), Is.EqualTo(25));
                Assert.That(calculator.CalcValue(npc, eProperty.ArcaneSyphon), Is.Zero);
            });
        }

        private sealed class TestPlayer : GamePlayer
        {
            private TestPlayer() : base(null, null) { }
        }

        private sealed class TestBot : GameBot
        {
            private TestBot() : base((OfflineWorldBotRecord)null) { }
        }

        private sealed class TestNpc : GameNPC
        {
            private TestNpc() { }
        }

        private static T Actor<T>() where T : GameLiving
        {
            T actor = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
            Field(typeof(GameLiving), actor, "<ItemBonus>k__BackingField", new PropertyIndexer());
            return actor;
        }

        private static void Field(Type type, object target, string name, object value) =>
            type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
    }
}
