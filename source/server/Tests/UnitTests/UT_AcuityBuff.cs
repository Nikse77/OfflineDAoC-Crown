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
    /// Owner 2026-12-20: acuity buffs raise the mana stat of every class that uses acuity, healers included
    /// (Cleric Piety, Druid Empathy...), exactly as item acuity already did.
    /// </summary>
    [TestFixture]
    public class UT_AcuityBuff
    {
        [Test]
        public void AcuityBuffRaisesPietyForClericPlayerAndBot()
        {
            TestPlayer player = Actor<TestPlayer>(new ClassCleric());
            TestBot bot = Actor<TestBot>(new ClassCleric());
            player.BaseBuffBonusCategory[eProperty.Acuity] = 24;
            bot.BaseBuffBonusCategory[eProperty.Acuity] = 24;
            StatCalculator calculator = new();

            Assert.Multiple(() =>
            {
                Assert.That(calculator.CalcValueFromBuffs(player, eProperty.Piety), Is.EqualTo(24));
                Assert.That(calculator.CalcValueFromBuffs(bot, eProperty.Piety), Is.EqualTo(24));
            });
        }

        [Test]
        public void AcuityBuffStillSkipsPureMeleeAndStealthers()
        {
            TestPlayer melee = Actor<TestPlayer>(new ClassArmsman());
            TestPlayer stealther = Actor<TestPlayer>(new ClassHunter());
            melee.BaseBuffBonusCategory[eProperty.Acuity] = 24;
            stealther.BaseBuffBonusCategory[eProperty.Acuity] = 24;
            StatCalculator calculator = new();

            Assert.That(calculator.CalcValueFromBuffs(melee, eProperty.Piety), Is.Zero);
            Assert.That(calculator.CalcValueFromBuffs(stealther, eProperty.Dexterity), Is.Zero);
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
            Field(actor is GameBot ? typeof(GameBot) : typeof(GamePlayer), actor, "m_characterClass", characterClass);
            actor.Level = 50;
            return actor;
        }

        private static void Field(Type type, object target, string name, object value) =>
            type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
    }
}
