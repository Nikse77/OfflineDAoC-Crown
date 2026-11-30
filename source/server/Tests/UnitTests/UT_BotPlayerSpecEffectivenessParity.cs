using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.PlayerClass;
using DOL.GS.Spells;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots use the same specialization-driven buff and debuff effectiveness.</summary>
    [TestFixture]
    public class UT_BotPlayerSpecEffectivenessParity
    {
        [Test]
        public void PlayerAndBotUseSpecEffectivenessWhileNpcDoesNot()
        {
            GamePlayer player = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
            GameBot bot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(GameBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(SingleStatBuff.UsesSpecEffectiveness(player), Is.True);
                Assert.That(SingleStatBuff.UsesSpecEffectiveness(bot), Is.True);
                Assert.That(SingleStatBuff.UsesSpecEffectiveness(npc), Is.False);
            });
        }

        [Test]
        public void PlayerAndBotListCasterStatusMatches()
        {
            WizardPlayer player = (WizardPlayer)RuntimeHelpers.GetUninitializedObject(typeof(WizardPlayer));
            WizardBot bot = (WizardBot)RuntimeHelpers.GetUninitializedObject(typeof(WizardBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(SingleStatBuff.IsListCaster(player), Is.True);
                Assert.That(SingleStatBuff.IsListCaster(bot), Is.True);
                Assert.That(SingleStatBuff.IsListCaster(npc), Is.False);
            });
        }

        private sealed class WizardPlayer : GamePlayer
        {
            private WizardPlayer() : base(null, null) { }
            public override ICharacterClass CharacterClass => new ClassWizard();
        }

        private sealed class WizardBot : GameBot
        {
            private WizardBot() : base((OfflineWorldBotRecord)null) { }
            public override ICharacterClass CharacterClass => new ClassWizard();
        }
    }
}
