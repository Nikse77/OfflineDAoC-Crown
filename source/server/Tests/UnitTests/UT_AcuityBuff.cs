using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.GS;
using DOL.GS.PlayerClass;
using DOL.GS.PropertyCalc;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-12-21 (live rule): the Acuity buff raises the mana stat of pure casters only;
    /// the item Acuity bonus still raises the casting stat of every class that uses it, healers included.
    /// </summary>
    [TestFixture]
    public class UT_AcuityBuff
    {
        [Test]
        public void AcuityBuffRaisesManaStatForPureCasterPlayerAndBot()
        {
            TestPlayer player = Actor<TestPlayer>(new ClassWizard());
            TestBot bot = Actor<TestBot>(new ClassRunemaster());
            player.BaseBuffBonusCategory[eProperty.Acuity] = 24;
            bot.BaseBuffBonusCategory[eProperty.Acuity] = 24;
            StatCalculator calculator = new();

            Assert.Multiple(() =>
            {
                Assert.That(calculator.CalcValueFromBuffs(player, eProperty.Intelligence), Is.EqualTo(24));
                Assert.That(calculator.CalcValueFromBuffs(bot, eProperty.Piety), Is.EqualTo(24));
            });
        }

        [Test]
        public void AcuityBuffDoesNotRaiseManaStatForHealersOrHybrids()
        {
            TestPlayer cleric = Actor<TestPlayer>(new ClassCleric());
            TestBot healerBot = Actor<TestBot>(new ClassHealer());
            TestPlayer druid = Actor<TestPlayer>(new ClassDruid());
            TestPlayer shaman = Actor<TestPlayer>(new ClassShaman());
            TestPlayer paladin = Actor<TestPlayer>(new ClassPaladin());
            foreach (GameLiving actor in new GameLiving[] { cleric, healerBot, druid, shaman, paladin })
                actor.BaseBuffBonusCategory[eProperty.Acuity] = 24;
            StatCalculator calculator = new();

            Assert.Multiple(() =>
            {
                Assert.That(calculator.CalcValueFromBuffs(cleric, eProperty.Piety), Is.Zero);
                Assert.That(calculator.CalcValueFromBuffs(healerBot, eProperty.Piety), Is.Zero);
                Assert.That(calculator.CalcValueFromBuffs(druid, eProperty.Empathy), Is.Zero);
                Assert.That(calculator.CalcValueFromBuffs(shaman, eProperty.Piety), Is.Zero);
                Assert.That(calculator.CalcValueFromBuffs(paladin, eProperty.Piety), Is.Zero);
            });
        }

        [Test]
        public void ItemAcuityStillRaisesCastingStatForHealers()
        {
            TestPlayer cleric = Actor<TestPlayer>(new ClassCleric());
            TestBot clericBot = Actor<TestBot>(new ClassCleric());
            TestPlayer druid = Actor<TestPlayer>(new ClassDruid());
            foreach (GameLiving actor in new GameLiving[] { cleric, clericBot, druid })
            {
                actor.ItemBonus[eProperty.Acuity] = 13;
                actor.ItemBonus[eProperty.AcuCapBonus] = 13;
            }
            StatCalculator calculator = new();

            Assert.Multiple(() =>
            {
                Assert.That(calculator.CalcValueFromItems(cleric, eProperty.Piety), Is.EqualTo(13));
                Assert.That(calculator.CalcValueFromItems(clericBot, eProperty.Piety), Is.EqualTo(13));
                Assert.That(calculator.CalcValueFromItems(druid, eProperty.Empathy), Is.EqualTo(13));
            });
        }

        private sealed class TestPlayer : GamePlayer
        {
            private TestPlayer() : base(null, null) { }
            public override byte Level { get; set; }
        }

        private sealed class TestBot : GameBot
        {
            private TestBot() : base((OfflineWorldBotRecord)null) { }
            public override byte Level { get; set; }
        }

        private static T Actor<T>(ICharacterClass characterClass) where T : GameLiving
        {
            T actor = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
            Field(typeof(GameLiving), actor, "<BaseBuffBonusCategory>k__BackingField", new PropertyIndexer());
            Field(typeof(GameLiving), actor, "<SpecBuffBonusCategory>k__BackingField", new PropertyIndexer());
            Field(typeof(GameLiving), actor, "<ItemBonus>k__BackingField", new PropertyIndexer());
            Field(actor is GameBot ? typeof(GameBot) : typeof(GamePlayer), actor, "m_characterClass", characterClass);
            actor.Level = 50;
            return actor;
        }

        private static void Field(Type type, object target, string name, object value) =>
            type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
    }
}
