using System.Runtime.CompilerServices;
using DOL.GS;
using DOL.GS.Spells;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots both use shield block and bladeturn against arrows.</summary>
    [TestFixture]
    public class UT_BotPlayerArcheryDefenseParity
    {
        [Test]
        public void PlayerAndBotUseArcheryDefenseWhileNpcDoesNot()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(ArrowSpellHandler.UsesPlayerShieldBlock(player), Is.True);
                Assert.That(ArrowSpellHandler.UsesPlayerShieldBlock(bot), Is.True);
                Assert.That(ArrowSpellHandler.UsesPlayerShieldBlock(npc), Is.False);
                Assert.That(Archery.UsesPlayerBladeturn(player), Is.True);
                Assert.That(Archery.UsesPlayerBladeturn(bot), Is.True);
                Assert.That(Archery.UsesPlayerBladeturn(npc), Is.False);
            });
        }
    }
}
