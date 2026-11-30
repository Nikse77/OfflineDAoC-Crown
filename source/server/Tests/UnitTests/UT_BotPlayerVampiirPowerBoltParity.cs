using System.Runtime.CompilerServices;
using DOL.GS;
using DOL.GS.Spells;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots lose mana to the Vampiir power bolt by the same rule.</summary>
    [TestFixture]
    public class UT_BotPlayerVampiirPowerBoltParity
    {
        [Test]
        public void PlayerAndBotUsePlayerPowerRulesWhileNpcDoesNot()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(VampiirBoltSpellHandler.UsesPlayerPowerRules(player), Is.True);
                Assert.That(VampiirBoltSpellHandler.UsesPlayerPowerRules(bot), Is.True);
                Assert.That(VampiirBoltSpellHandler.UsesPlayerPowerRules(npc), Is.False);
            });
        }

        [Test]
        public void PowerDrainedUsesMaxManaAndCapsAtCurrentMana()
        {
            Assert.Multiple(() =>
            {
                Assert.That(VampiirBoltSpellHandler.PowerDrained(1000, 1000, 50), Is.EqualTo(200));
                Assert.That(VampiirBoltSpellHandler.PowerDrained(1000, 100, 50), Is.EqualTo(100));
                Assert.That(VampiirBoltSpellHandler.PowerDrained(1000, 1000, 125), Is.EqualTo(500));
                Assert.That(VampiirBoltSpellHandler.PowerDrained(1000, 1000, 0), Is.EqualTo(0));
                Assert.That(VampiirBoltSpellHandler.PowerDrained(0, 100, 50), Is.EqualTo(0));
            });
        }
    }
}
