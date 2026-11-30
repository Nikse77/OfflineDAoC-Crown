using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.Keeps;
using DOL.GS.PlayerClass;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: Vampiir melee hits return mana for players and gamebots alike.</summary>
    [TestFixture]
    public class UT_BotPlayerVampiirMeleeManaParity
    {
        [Test]
        public void VampiirMeleeManaAppliesOnlyToPlayerLikeVampiirs()
        {
            GamePlayer vampiirPlayer = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(VampiirPlayer));
            GameBot vampiirBot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(VampiirBot));
            GamePlayer wizardPlayer = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(WizardPlayer));
            GameBot wizardBot = (GameBot)RuntimeHelpers.GetUninitializedObject(typeof(WizardBot));
            GameNPC npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));

            Assert.Multiple(() =>
            {
                Assert.That(AttackComponent.AppliesVampiirMeleeMana(vampiirPlayer), Is.True);
                Assert.That(AttackComponent.AppliesVampiirMeleeMana(vampiirBot), Is.True);
                Assert.That(AttackComponent.AppliesVampiirMeleeMana(wizardPlayer), Is.False);
                Assert.That(AttackComponent.AppliesVampiirMeleeMana(wizardBot), Is.False);
                Assert.That(AttackComponent.AppliesVampiirMeleeMana(npc), Is.False);
            });
        }

        [Test]
        public void VampiirMeleeHitReturnsManaForBot()
        {
            VampiirBot bot = NewBot();
            bot.Mana = 0;

            AttackComponent.ApplyVampiirMeleeMana(bot, Hit(100), null);

            Assert.That(bot.Mana, Is.EqualTo(50));
        }

        [Test]
        public void VampiirMeleeManaIgnoresMissesAndKeeps()
        {
            VampiirBot bot = NewBot();
            bot.Mana = 0;

            AttackData missed = Hit(100);
            missed.AttackResult = eAttackResult.Missed;
            AttackComponent.ApplyVampiirMeleeMana(bot, missed, null);

            GameKeepComponent keep = (GameKeepComponent)RuntimeHelpers.GetUninitializedObject(typeof(GameKeepComponent));
            AttackComponent.ApplyVampiirMeleeMana(bot, Hit(100), keep);

            Assert.That(bot.Mana, Is.EqualTo(0));
        }

        [Test]
        public void VampiirMeleeManaPercentClampsBetweenOneAndFifteen()
        {
            Assert.Multiple(() =>
            {
                Assert.That(AttackComponent.VampiirMeleeManaPercent(50, 0, 0), Is.EqualTo(1));
                Assert.That(AttackComponent.VampiirMeleeManaPercent(50, 100, 0), Is.EqualTo(5));
                Assert.That(AttackComponent.VampiirMeleeManaPercent(50, 1000, 0), Is.EqualTo(15));
                Assert.That(AttackComponent.VampiirMeleeManaPercent(40, 200, 0), Is.EqualTo(15));
            });
        }

        private static VampiirBot NewBot()
        {
            VampiirBot bot = (VampiirBot)RuntimeHelpers.GetUninitializedObject(typeof(VampiirBot));
            bot.Level = 50;
            return bot;
        }

        private static AttackData Hit(int damage) => new()
        {
            AttackResult = eAttackResult.HitUnstyled,
            Damage = damage,
            CriticalDamage = 0,
        };

        private sealed class VampiirPlayer : GamePlayer
        {
            private VampiirPlayer() : base(null, null) { }
            public override ICharacterClass CharacterClass => new ClassVampiir();
        }

        private sealed class VampiirBot : GameBot
        {
            private int _mana;
            private VampiirBot() : base((OfflineWorldBotRecord)null) { }
            public override ICharacterClass CharacterClass => new ClassVampiir();
            public override int MaxMana => 1000;
            public override int Mana { get => _mana; set => _mana = value; }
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
