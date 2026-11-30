using System.Runtime.CompilerServices;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots use the player-vs-player to-hit rules together.</summary>
    [TestFixture]
    public class UT_BotPlayerPvpToHitParity
    {
        [Test]
        public void OnlyPlayerLikePairsUseThePvpToHitRules()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(GameLiving.IsPvpPair(player, player), Is.True);
                Assert.That(GameLiving.IsPvpPair(player, bot), Is.True);
                Assert.That(GameLiving.IsPvpPair(bot, bot), Is.True);
                Assert.That(GameLiving.IsPvpPair(player, npc), Is.False);
                Assert.That(GameLiving.IsPvpPair(bot, npc), Is.False);
                Assert.That(GameLiving.IsPvpPair(npc, npc), Is.False);
            });
        }
    }
}
