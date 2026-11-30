using System.Runtime.CompilerServices;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots both resolve offensive weapon procs.</summary>
    [TestFixture]
    public class UT_BotPlayerWeaponProcParity
    {
        [Test]
        public void PlayerAndBotUseWeaponProcsWhileNpcDoesNot()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(GameLiving.CanUseWeaponProcs(player), Is.True);
                Assert.That(GameLiving.CanUseWeaponProcs(bot), Is.True);
                Assert.That(GameLiving.CanUseWeaponProcs(npc), Is.False);
            });
        }
    }
}
