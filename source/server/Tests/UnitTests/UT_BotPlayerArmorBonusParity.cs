using System.Runtime.CompilerServices;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots share the armor Bonus miss-chance rules.</summary>
    [TestFixture]
    public class UT_BotPlayerArmorBonusParity
    {
        [Test]
        public void PlayerAndBotUseTheArmorBonusWhileNpcDoesNot()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(AttackComponent.UsesPlayerArmorBonus(player), Is.True);
                Assert.That(AttackComponent.UsesPlayerArmorBonus(bot), Is.True);
                Assert.That(AttackComponent.UsesPlayerArmorBonus(npc), Is.False);
            });
        }

        [Test]
        public void OnlyPlayerLikePairsUseTheFlatPvpArmorBonus()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(AttackComponent.UsesFlatPvpArmorBonus(player, player), Is.True);
                Assert.That(AttackComponent.UsesFlatPvpArmorBonus(player, bot), Is.True);
                Assert.That(AttackComponent.UsesFlatPvpArmorBonus(bot, bot), Is.True);
                Assert.That(AttackComponent.UsesFlatPvpArmorBonus(player, npc), Is.False);
                Assert.That(AttackComponent.UsesFlatPvpArmorBonus(bot, npc), Is.False);
            });
        }
    }
}
