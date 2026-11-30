using System.Runtime.CompilerServices;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots both suffer resurrection illness.</summary>
    [TestFixture]
    public class UT_BotPlayerResurrectionIllnessParity
    {
        [Test]
        public void PlayerAndBotUseResurrectionIllnessWhileNpcDoesNot()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(ResurrectionIllnessECSGameEffect.UsesPlayerResurrectionIllness(player), Is.True);
                Assert.That(ResurrectionIllnessECSGameEffect.UsesPlayerResurrectionIllness(bot), Is.True);
                Assert.That(ResurrectionIllnessECSGameEffect.UsesPlayerResurrectionIllness(npc), Is.False);
            });
        }

        [Test]
        public void GamebotEffectivenessIsWritable()
        {
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));

            bot.Effectiveness = 0.90;
            Assert.That(bot.Effectiveness, Is.EqualTo(0.90).Within(0.0001));

            ((IGamePlayer)bot).Effectiveness = 0.80;
            Assert.That(bot.Effectiveness, Is.EqualTo(0.80).Within(0.0001));
        }
    }
}
