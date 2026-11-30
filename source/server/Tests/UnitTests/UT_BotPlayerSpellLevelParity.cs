using System.Runtime.CompilerServices;
using DOL.GS;
using DOL.GS.Spells;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots use the same specialization caster for spell hit chance.</summary>
    [TestFixture]
    public class UT_BotPlayerSpellLevelParity
    {
        [Test]
        public void PlayerAndBotResolveThemselvesWhileNpcRemainsNpc()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(SpellHandler.ResolveSpecCaster(player), Is.SameAs(player));
                Assert.That(SpellHandler.ResolveSpecCaster(bot), Is.SameAs(bot));
                Assert.That(SpellHandler.ResolveSpecCaster(npc), Is.SameAs(npc));
                Assert.That(GameLiving.IsPlayerLike(SpellHandler.ResolveSpecCaster(player)), Is.True);
                Assert.That(GameLiving.IsPlayerLike(SpellHandler.ResolveSpecCaster(bot)), Is.True);
                Assert.That(GameLiving.IsPlayerLike(SpellHandler.ResolveSpecCaster(npc)), Is.False);
            });
        }
    }
}
