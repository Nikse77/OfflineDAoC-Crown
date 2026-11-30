using System.Runtime.CompilerServices;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots share the 50% critical damage cap.</summary>
    [TestFixture]
    public class UT_BotPlayerCriticalDamageParity
    {
        [Test]
        public void PlayerAndBotUseThePlayerCriticalDamageCap()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(GameLiving.CriticalDamageCap(player), Is.EqualTo(0.5));
                Assert.That(GameLiving.CriticalDamageCap(bot), Is.EqualTo(0.5));
                Assert.That(GameLiving.CriticalDamageCap(npc), Is.EqualTo(1.0));
            });
        }
    }
}
