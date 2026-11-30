using System.Runtime.CompilerServices;
using DOL.GS;
using DOL.GS.Spells;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots can be silenced; ordinary NPCs cannot.</summary>
    [TestFixture]
    public class UT_BotPlayerSilenceParity
    {
        [Test]
        public void PlayerAndBotCanBeSilencedWhileNpcCannot()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(SilenceSpellHandler.AppliesPlayerSilence(player), Is.True);
                Assert.That(SilenceSpellHandler.AppliesPlayerSilence(bot), Is.True);
                Assert.That(SilenceSpellHandler.AppliesPlayerSilence(npc), Is.False);
            });
        }
    }
}
