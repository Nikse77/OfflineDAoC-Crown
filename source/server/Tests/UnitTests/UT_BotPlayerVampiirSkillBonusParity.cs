using System.Runtime.CompilerServices;
using DOL.GS;
using DOL.GS.Spells;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots both suffer the Vampiir skill bonus debuff.</summary>
    [TestFixture]
    public class UT_BotPlayerVampiirSkillBonusParity
    {
        [Test]
        public void PlayerAndBotSufferSkillBonusDebuffWhileNpcDoesNot()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(VampiirSkillBonusDeBuff.AppliesSkillBonusDebuff(player), Is.True);
                Assert.That(VampiirSkillBonusDeBuff.AppliesSkillBonusDebuff(bot), Is.True);
                Assert.That(VampiirSkillBonusDeBuff.AppliesSkillBonusDebuff(npc), Is.False);
            });
        }
    }
}
