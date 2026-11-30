using System.Runtime.CompilerServices;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots both receive the extra player armor factor per level.</summary>
    [TestFixture]
    public class UT_BotPlayerExtraArmorFactorParity
    {
        [Test]
        public void PlayerBotAndDummyUseExtraArmorFactorWhileNpcDoesNot()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameTrainingDummy dummy = (GameTrainingDummy)RuntimeHelpers.GetUninitializedObject(typeof(GameTrainingDummy));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(AttackComponent.UsesPlayerExtraArmorFactor(player), Is.True);
                Assert.That(AttackComponent.UsesPlayerExtraArmorFactor(bot), Is.True);
                Assert.That(AttackComponent.UsesPlayerExtraArmorFactor(dummy), Is.True);
                Assert.That(AttackComponent.UsesPlayerExtraArmorFactor(npc), Is.False);
            });
        }
    }
}
