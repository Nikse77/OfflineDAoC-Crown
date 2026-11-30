using System.Runtime.CompilerServices;
using DOL.GS;
using DOL.GS.Styles;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots both consume the StyleAbsorb bonus.</summary>
    [TestFixture]
    public class UT_BotPlayerStyleAbsorbParity
    {
        [Test]
        public void PlayerAndBotUseStyleAbsorbWhileNpcDoesNot()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(StyleProcessor.UsesStyleAbsorb(player), Is.True);
                Assert.That(StyleProcessor.UsesStyleAbsorb(bot), Is.True);
                Assert.That(StyleProcessor.UsesStyleAbsorb(npc), Is.False);
            });
        }
    }
}
