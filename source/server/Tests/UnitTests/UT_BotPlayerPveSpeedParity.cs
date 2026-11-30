using System.Runtime.CompilerServices;
using DOL.GS;
using DOL.GS.PropertyCalc;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots receive the same out-of-combat PvE run speed.</summary>
    [TestFixture]
    public class UT_BotPlayerPveSpeedParity
    {
        [Test]
        public void PveSpeedAppliesToPlayerAndBotWhileNpcDoesNot()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(MaxSpeedCalculator.UsesPveOutOfCombatSpeed(true, player, 1, false, false, false), Is.True);
                Assert.That(MaxSpeedCalculator.UsesPveOutOfCombatSpeed(true, bot, 1, false, false, false), Is.True);
                Assert.That(MaxSpeedCalculator.UsesPveOutOfCombatSpeed(true, npc, 1, false, false, false), Is.False);
            });
        }

        [Test]
        public void PveSpeedRequiresThePlayerConditions()
        {
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));

            Assert.Multiple(() =>
            {
                Assert.That(MaxSpeedCalculator.UsesPveOutOfCombatSpeed(false, bot, 1, false, false, false), Is.False);
                Assert.That(MaxSpeedCalculator.UsesPveOutOfCombatSpeed(true, bot, 1.2, false, false, false), Is.False);
                Assert.That(MaxSpeedCalculator.UsesPveOutOfCombatSpeed(true, bot, 1, true, false, false), Is.False);
                Assert.That(MaxSpeedCalculator.UsesPveOutOfCombatSpeed(true, bot, 1, false, true, false), Is.False);
                Assert.That(MaxSpeedCalculator.UsesPveOutOfCombatSpeed(true, bot, 1, false, false, true), Is.False);
            });
        }
    }
}
