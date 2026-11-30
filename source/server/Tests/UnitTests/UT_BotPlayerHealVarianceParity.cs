using System.Runtime.CompilerServices;
using DOL.GS;
using DOL.GS.Spells;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots healers use the same specialization-based variance.</summary>
    [TestFixture]
    public class UT_BotPlayerHealVarianceParity
    {
        [Test]
        public void PlayerAndBotUseHealVarianceWhileNpcDoesNot()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(HealSpellHandler.UsesPlayerHealVariance(player), Is.True);
                Assert.That(HealSpellHandler.UsesPlayerHealVariance(bot), Is.True);
                Assert.That(HealSpellHandler.UsesPlayerHealVariance(npc), Is.False);
            });
        }
    }
}
