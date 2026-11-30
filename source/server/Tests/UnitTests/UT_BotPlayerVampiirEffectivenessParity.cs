using System.Runtime.CompilerServices;
using DOL.GS;
using DOL.GS.Spells;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots both suffer the Vampiir effectiveness debuff.</summary>
    [TestFixture]
    public class UT_BotPlayerVampiirEffectivenessParity
    {
        [Test]
        public void PlayerAndBotSufferEffectivenessDebuffWhileNpcDoesNot()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(VampiirEffectivenessDeBuff.AppliesEffectivenessDebuff(player), Is.True);
                Assert.That(VampiirEffectivenessDeBuff.AppliesEffectivenessDebuff(bot), Is.True);
                Assert.That(VampiirEffectivenessDeBuff.AppliesEffectivenessDebuff(npc), Is.False);
            });
        }

        [Test]
        public void DebuffReducesEffectivenessAndNeverGoesBelowZero()
        {
            Assert.Multiple(() =>
            {
                Assert.That(VampiirEffectivenessDeBuff.DebuffedEffectiveness(1.0, 30), Is.EqualTo(0.7).Within(0.0001));
                Assert.That(VampiirEffectivenessDeBuff.DebuffedEffectiveness(0.8, 50), Is.EqualTo(0.4).Within(0.0001));
                Assert.That(VampiirEffectivenessDeBuff.DebuffedEffectiveness(1.0, 100), Is.EqualTo(0.0));
                Assert.That(VampiirEffectivenessDeBuff.DebuffedEffectiveness(1.0, 150), Is.EqualTo(0.0));
            });
        }
    }
}
