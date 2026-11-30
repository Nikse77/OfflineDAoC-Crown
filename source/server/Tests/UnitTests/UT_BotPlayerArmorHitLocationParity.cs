using System.Runtime.CompilerServices;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots get an armor hit location; NPCs do not.</summary>
    [TestFixture]
    public class UT_BotPlayerArmorHitLocationParity
    {
        [Test]
        public void PlayerAndBotGetAnArmorHitLocationWhileNpcDoesNot()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
            AttackData ad = new();

            Assert.Multiple(() =>
            {
                Assert.That(GameLiving.CalculateArmorHitLocation(player, ad), Is.Not.EqualTo(eArmorSlot.NOTSET));
                Assert.That(GameLiving.CalculateArmorHitLocation(bot, ad), Is.Not.EqualTo(eArmorSlot.NOTSET));
                Assert.That(GameLiving.CalculateArmorHitLocation(npc, ad), Is.EqualTo(eArmorSlot.NOTSET));
            });
        }
    }
}
