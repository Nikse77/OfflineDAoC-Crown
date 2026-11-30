using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: attacking a gamebot disables Camouflage like attacking a player.</summary>
    [TestFixture]
    public class UT_BotPlayerCamouflageParity
    {
        [Test]
        public void PlayerAndBotDisableCamouflageWhilePlainNpcDoesNot()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = NewPlainNpc();

            Assert.Multiple(() =>
            {
                Assert.That(AttackComponent.DisablesCamouflageOnTarget(player), Is.True);
                Assert.That(AttackComponent.DisablesCamouflageOnTarget(bot), Is.True);
                Assert.That(AttackComponent.DisablesCamouflageOnTarget(npc), Is.False);
            });
        }

        private static GameNPC NewPlainNpc()
        {
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
            typeof(GameNPC).GetField("m_brains", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(npc, new System.Collections.ArrayList());
            return npc;
        }
    }
}
