using System.Runtime.CompilerServices;
using DOL.GS;
using DOL.GS.spells;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots lose mana to the Valkyrie Power Rend style by the same rule.</summary>
    [TestFixture]
    public class UT_BotPlayerPowerRendParity
    {
        [Test]
        public void PlayerAndBotUsePowerRendWhileNpcDoesNot()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(PowerRendSpellHandler.UsesPlayerPowerRend(player), Is.True);
                Assert.That(PowerRendSpellHandler.UsesPlayerPowerRend(bot), Is.True);
                Assert.That(PowerRendSpellHandler.UsesPlayerPowerRend(npc), Is.False);
            });
        }

        [Test]
        public void PowerRendValueCapsAtCurrentMana()
        {
            Assert.Multiple(() =>
            {
                Assert.That(PowerRendSpellHandler.PowerRendValue(1000, 500, 0.10, 1.0), Is.EqualTo(100));
                Assert.That(PowerRendSpellHandler.PowerRendValue(1000, 50, 0.10, 1.0), Is.EqualTo(50));
                Assert.That(PowerRendSpellHandler.PowerRendValue(1000, 500, 0.10, 1.36), Is.EqualTo(136));
                Assert.That(PowerRendSpellHandler.PowerRendValue(1000, 500, 0.10, 0.0), Is.EqualTo(0));
            });
        }
    }
}
