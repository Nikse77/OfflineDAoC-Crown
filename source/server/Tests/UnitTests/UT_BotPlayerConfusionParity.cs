using System.Runtime.CompilerServices;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots are interrupted by Confusion; ordinary NPCs keep aggro confusion.</summary>
    [TestFixture]
    public class UT_BotPlayerConfusionParity
    {
        [Test]
        public void PlayerAndBotUsePlayerConfusionWhileNpcDoesNot()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(ConfusionECSGameEffect.UsesPlayerConfusion(player), Is.True);
                Assert.That(ConfusionECSGameEffect.UsesPlayerConfusion(bot), Is.True);
                Assert.That(ConfusionECSGameEffect.UsesPlayerConfusion(npc), Is.False);
            });
        }
    }
}
