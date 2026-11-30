using System.Runtime.CompilerServices;
using DOL.GS;
using DOL.GS.Spells;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots use the same percentage power heal rule.</summary>
    [TestFixture]
    public class UT_BotPlayerPowerHealAmountParity
    {
        [Test]
        public void PlayerAndBotUseCasterPowerHealWhileNpcDoesNot()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(PowerHealSpellHandler.UsesCasterPowerHealAmount(player), Is.True);
                Assert.That(PowerHealSpellHandler.UsesCasterPowerHealAmount(bot), Is.True);
                Assert.That(PowerHealSpellHandler.UsesCasterPowerHealAmount(npc), Is.False);
            });
        }

        [Test]
        public void PowerHealAmountHandlesFixedAndPercentageValues()
        {
            Assert.Multiple(() =>
            {
                Assert.That(PowerHealSpellHandler.PowerHealAmount(50, 1000), Is.EqualTo(50));
                Assert.That(PowerHealSpellHandler.PowerHealAmount(0, 1000), Is.EqualTo(0));
                Assert.That(PowerHealSpellHandler.PowerHealAmount(-50, 1000), Is.EqualTo(500));
                Assert.That(PowerHealSpellHandler.PowerHealAmount(-99, 500), Is.EqualTo(495));
            });
        }
    }
}
