using System.Runtime.CompilerServices;
using DOL.GS;
using DOL.GS.PropertyCalc;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: the NPC low-health speed penalty does not apply to players or gamebots.</summary>
    [TestFixture]
    public class UT_BotPlayerLowHealthSpeedParity
    {
        [Test]
        public void OnlyOrdinaryNpcsUseTheLowHealthSpeedPenalty()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(MaxSpeedCalculator.UsesNpcLowHealthSpeedPenalty(player), Is.False);
                Assert.That(MaxSpeedCalculator.UsesNpcLowHealthSpeedPenalty(bot), Is.False);
                Assert.That(MaxSpeedCalculator.UsesNpcLowHealthSpeedPenalty(npc), Is.True);
            });
        }
    }
}
