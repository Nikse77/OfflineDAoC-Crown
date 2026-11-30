using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots share item Conversion damage reduction and resource return.</summary>
    [TestFixture]
    public class UT_BotPlayerConversionParity
    {
        [Test]
        public void PlayerAndBotUseTheConversionFactorWhileNpcDoesNot()
        {
            TestPlayer player = Actor<TestPlayer>();
            TestBot bot = Actor<TestBot>();
            TestNpc npc = Actor<TestNpc>();

            Assert.Multiple(() =>
            {
                Assert.That(AttackComponent.CalculateTargetConversionFactor(player), Is.EqualTo(0.90).Within(0.001));
                Assert.That(AttackComponent.CalculateTargetConversionFactor(bot), Is.EqualTo(0.90).Within(0.001));
                Assert.That(AttackComponent.CalculateTargetConversionFactor(npc), Is.EqualTo(1.0).Within(0.001));
            });
        }

        [Test]
        public void BotReceivesConversionPowerAndEndurance()
        {
            TestBot bot = Actor<TestBot>();
            bot.Mana = 50;
            bot.Endurance = 50;

            AttackComponent.ApplyTargetConversionRegen(bot, 10);

            Assert.Multiple(() =>
            {
                Assert.That(bot.Mana, Is.EqualTo(60));
                Assert.That(bot.Endurance, Is.EqualTo(60));
            });
        }

        private sealed class TestPlayer : GamePlayer
        {
            private TestPlayer() : base(null, null) { }
            public override int GetModified(eProperty property) => 10;
        }

        private sealed class TestBot : GameBot
        {
            private TestBot() : base((OfflineWorldBotRecord)null) { }
            public override int MaxMana => 100;
            public override int MaxEndurance => 100;
            public override int GetModified(eProperty property) => 10;
            public override void StartPowerRegeneration() { }
            public override void StartEnduranceRegeneration() { }
        }

        private sealed class TestNpc : GameNPC
        {
            private TestNpc() { }
            public override int GetModified(eProperty property) => 10;
        }

        private static T Actor<T>() where T : GameLiving
        {
            T actor = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
            return actor;
        }
    }
}
