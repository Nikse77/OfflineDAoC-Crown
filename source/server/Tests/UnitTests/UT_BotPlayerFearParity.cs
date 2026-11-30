using System.Runtime.CompilerServices;
using DOL.GS;
using DOL.GS.Spells;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: Fear targets ordinary NPCs and pets, not players or gamebots.</summary>
    [TestFixture]
    public class UT_BotPlayerFearParity
    {
        [Test]
        public void PlayerAndBotAreImmuneToFearWhileNpcIsNot()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(FearSpellHandler.CanFear(player), Is.False);
                Assert.That(FearSpellHandler.CanFear(bot), Is.False);
                Assert.That(FearSpellHandler.CanFear(npc), Is.True);
            });
        }
    }
}
