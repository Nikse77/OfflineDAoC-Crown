using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.PlayerClass;
using DOL.GS.Spells;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots of the same class receive the same power regeneration rules.</summary>
    [TestFixture]
    public class UT_BotPlayerPowerRegenParity
    {
        [Test]
        public void VampiirIsExcludedForPlayerAndBotWhileWizardIsNot()
        {
            GamePlayer vampiirPlayer = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(VampiirPlayer));
            GameBot vampiirBot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(VampiirBot));
            GamePlayer wizardPlayer = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(WizardPlayer));
            GameBot wizardBot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(WizardBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(PowerRegenSpellHandler.PowerRegenHasNoEffect(vampiirPlayer), Is.True);
                Assert.That(PowerRegenSpellHandler.PowerRegenHasNoEffect(vampiirBot), Is.True);
                Assert.That(PowerRegenSpellHandler.PowerRegenHasNoEffect(wizardPlayer), Is.False);
                Assert.That(PowerRegenSpellHandler.PowerRegenHasNoEffect(wizardBot), Is.False);
                Assert.That(PowerRegenSpellHandler.PowerRegenHasNoEffect(npc), Is.False);
            });
        }

        private sealed class VampiirPlayer : GamePlayer
        {
            private VampiirPlayer() : base(null, null) { }
            public override ICharacterClass CharacterClass => new ClassVampiir();
        }

        private sealed class VampiirBot : GameBot
        {
            private VampiirBot() : base((OfflineWorldBotRecord)null) { }
            public override ICharacterClass CharacterClass => new ClassVampiir();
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
