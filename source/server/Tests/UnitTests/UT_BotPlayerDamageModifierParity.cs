using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots use the same PvP/PvE damage modifiers.</summary>
    [TestFixture]
    public class UT_BotPlayerDamageModifierParity
    {
        [Test]
        public void PlayerAndBotUsePlayerDamageModifiersWhilePlainNpcDoesNot()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = NewPlainNpc();
            npc.Realm = eRealm.Albion;

            Assert.Multiple(() =>
            {
                Assert.That(AttackComponent.UsesPlayerDamageModifier(player), Is.True);
                Assert.That(AttackComponent.UsesPlayerDamageModifier(bot), Is.True);
                Assert.That(AttackComponent.UsesPlayerDamageModifier(npc), Is.False);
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
