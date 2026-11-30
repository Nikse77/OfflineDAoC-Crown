using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.PlayerClass;
using DOL.GS.PropertyCalc;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: players and gamebots use the same mana-pool rules, including Vampiirs and Champions.</summary>
    [TestFixture]
    public class UT_BotPlayerMaxManaParity
    {
        [Test]
        public void BotCalculateMaxManaMatchesPlayerRules()
        {
            GamePlayer vampiirPlayer = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(VampiirPlayer));
            GameBot vampiirBot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(VampiirBot));
            GameBot wizardBot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(WizardBot));
            GameBot championBot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(WarriorBot));
            championBot.Champion = true;
            championBot.ChampionLevel = 5;

            Assert.Multiple(() =>
            {
                Assert.That(vampiirPlayer.CalculateMaxMana(50, 100), Is.EqualTo(300));
                Assert.That(vampiirBot.CalculateMaxMana(50, 100), Is.EqualTo(300));
                Assert.That(wizardBot.CalculateMaxMana(50, 100), Is.EqualTo(300));
                Assert.That(championBot.CalculateMaxMana(50, 0), Is.EqualTo(100));
            });
        }

        [Test]
        public void ManaRuleChoosesStrengthForVampiirAndChampionPool()
        {
            Assert.Multiple(() =>
            {
                Assert.That(MaxManaCalculator.TryGetManaRule(new ClassVampiir(), false, 0, out eStat vampiirStat, out bool vampiirChampion), Is.True);
                Assert.That(vampiirStat, Is.EqualTo(eStat.STR));
                Assert.That(vampiirChampion, Is.False);

                Assert.That(MaxManaCalculator.TryGetManaRule(new ClassWizard(), false, 0, out eStat wizardStat, out _), Is.True);
                Assert.That(wizardStat, Is.EqualTo(eStat.INT));

                Assert.That(MaxManaCalculator.TryGetManaRule(new ClassWarrior(), false, 0, out _, out _), Is.False);

                Assert.That(MaxManaCalculator.TryGetManaRule(new ClassWarrior(), true, 5, out _, out bool championBase), Is.True);
                Assert.That(championBase, Is.True);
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

        private sealed class WizardBot : GameBot
        {
            private WizardBot() : base((OfflineWorldBotRecord)null) { }
            public override ICharacterClass CharacterClass => new ClassWizard();
        }

        private sealed class WarriorBot : GameBot
        {
            private WarriorBot() : base((OfflineWorldBotRecord)null) { }
            public override ICharacterClass CharacterClass => new ClassWarrior();
        }
    }
}
