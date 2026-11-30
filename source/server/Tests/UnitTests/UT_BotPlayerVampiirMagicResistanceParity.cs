using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.GS;
using DOL.GS.Effects;
using DOL.GS.Spells;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots can cancel Bedazzling Aura when Vampiir magic resistance starts.</summary>
    [TestFixture]
    public class UT_BotPlayerVampiirMagicResistanceParity
    {
        [Test]
        public void CancelBedazzlingAuraWorksForPlayerBotAndNpc()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            SetEffectList(player);
            SetEffectList(bot);
            SetEffectList(npc);

            Assert.DoesNotThrow(() =>
            {
                VampiirMagicResistance.CancelBedazzlingAura(player);
                VampiirMagicResistance.CancelBedazzlingAura(bot);
                VampiirMagicResistance.CancelBedazzlingAura(npc);
            });
        }

        private static void SetEffectList(GameLiving living) =>
            typeof(GameLiving).GetField("m_effects", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(living, new GameEffectList(living));
    }
}
