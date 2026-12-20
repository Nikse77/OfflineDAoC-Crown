using DOL.GS;
using DOL.GS.PlayerClass;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-10-30: self dexterity buffs first; acuity buffs only for the classes that use acuity (owner 2026-12-20: healers too).</summary>
    [TestFixture]
    public class UT_BotBuffRules
    {
        private static Spell NewSpell(eSpellType type, eSpellTarget target) =>
            new(new DOL.Database.DbSpell { Type = type.ToString(), Target = target.ToString() }, 1);

        [Test]
        public void AShamanCastsItsEnduranceRegenerationFirstAndNobodyElseDoes()
        {
            Spell endurance = NewSpell(eSpellType.EnduranceRegenBuff, eSpellTarget.REALM);
            Assert.That(BotBuffRules.CastsFirst(new ClassShaman(), endurance), Is.True);
            Assert.That(BotBuffRules.CastsFirst(new ClassShaman(), NewSpell(eSpellType.StrengthBuff, eSpellTarget.REALM)), Is.False);
            Assert.That(BotBuffRules.CastsFirst(new ClassWizard(), endurance), Is.False);
            Assert.That(BotBuffRules.CastsFirst(null, endurance), Is.False);
        }

        [TestCase(eSpellType.DexterityBuff, eSpellTarget.SELF, true)]
        [TestCase(eSpellType.DexterityQuicknessBuff, eSpellTarget.SELF, true)]
        [TestCase(eSpellType.DexterityBuff, eSpellTarget.REALM, true)]
        [TestCase(eSpellType.DexterityQuicknessBuff, eSpellTarget.REALM, true)]
        [TestCase(eSpellType.DexterityBuff, eSpellTarget.GROUP, true)]
        [TestCase(eSpellType.DexterityBuff, eSpellTarget.PET, false)]
        [TestCase(eSpellType.DexterityQuicknessBuff, eSpellTarget.PET, false)]
        [TestCase(eSpellType.StrengthBuff, eSpellTarget.SELF, false)]
        [TestCase(eSpellType.StrengthBuff, eSpellTarget.REALM, false)]
        public void TheOwnDexterityBuffsGoFirst(eSpellType type, eSpellTarget target, bool expected) =>
            Assert.That(BotBuffRules.IsOwnDexterityBuff(NewSpell(type, target)), Is.EqualTo(expected));

        [Test]
        public void NoSpellIsNotADexterityBuff() => Assert.That(BotBuffRules.IsOwnDexterityBuff(null), Is.False);

        [Test]
        public void CastersHealersAndManaHybridsUseAcuityWhileMeleeAndStealthersDoNot()
        {
            Assert.That(BotBuffRules.UsesAcuity(new ClassWizard()), Is.True);
            Assert.That(BotBuffRules.UsesAcuity(new ClassNecromancer()), Is.True);
            Assert.That(BotBuffRules.UsesAcuity(new ClassMentalist()), Is.True);
            Assert.That(BotBuffRules.UsesAcuity(new ClassAnimist()), Is.True);
            Assert.That(BotBuffRules.UsesAcuity(new ClassRunemaster()), Is.True);
            Assert.That(BotBuffRules.UsesAcuity(new ClassCleric()), Is.True, "healers use acuity too");
            Assert.That(BotBuffRules.UsesAcuity(new ClassDruid()), Is.True);
            Assert.That(BotBuffRules.UsesAcuity(new ClassShaman()), Is.True);
            Assert.That(BotBuffRules.UsesAcuity(new ClassHealer()), Is.True);
            Assert.That(BotBuffRules.UsesAcuity(new ClassValewalker()), Is.True);
            Assert.That(BotBuffRules.UsesAcuity(new ClassPaladin()), Is.True);
            Assert.That(BotBuffRules.UsesAcuity(new ClassArmsman()), Is.False);
            Assert.That(BotBuffRules.UsesAcuity(new ClassHunter()), Is.False);
        }

        [Test]
        public void AcuityBuffsAreWastedOnTargetsThatDoNotUseAcuity()
        {
            Assert.That(BotBuffRules.UsesAcuity((ICharacterClass)null), Is.False);
            Assert.That(BotBuffRules.UsesAcuity((GameLiving)null), Is.False);
            Assert.That(BotBuffRules.IsWastedOn(null, NewSpell(eSpellType.AcuityBuff, eSpellTarget.GROUP)), Is.True);
            // any other buff is never "wasted" by this rule
            Assert.That(BotBuffRules.IsWastedOn(null, NewSpell(eSpellType.StrengthBuff, eSpellTarget.GROUP)), Is.False);
        }

        [TestCase(eSpellType.CombatSpeedBuff, eSpellTarget.REALM, 0, true)]
        [TestCase(eSpellType.CombatSpeedBuff, eSpellTarget.REALM, 1, false)]   // a pulsing one is a song
        [TestCase(eSpellType.CombatSpeedBuff, eSpellTarget.GROUP, 0, false)]
        [TestCase(eSpellType.CombatSpeedBuff, eSpellTarget.SELF, 0, false)]
        [TestCase(eSpellType.StrengthBuff, eSpellTarget.REALM, 0, false)]
        public void TheRealmAttackSpeedBuffIsTheOneWithNoPulse(eSpellType type, eSpellTarget target, int pulse, bool expected) =>
            Assert.That(BotBuffRules.IsRealmCombatSpeedBuff(
                new(new DOL.Database.DbSpell { Type = type.ToString(), Target = target.ToString(), Pulse = pulse }, 1)), Is.EqualTo(expected));

        [Test]
        public void TheRealmAttackSpeedBuffIsWastedOnAPureCasterOnly()
        {
            Spell gust = NewSpell(eSpellType.CombatSpeedBuff, eSpellTarget.REALM);
            Assert.That(BotBuffRules.IsPureCaster(new ClassTheurgist()), Is.True);
            Assert.That(BotBuffRules.IsPureCaster(new ClassWizard()), Is.True);
            Assert.That(BotBuffRules.IsPureCaster(new ClassCleric()), Is.False);
            Assert.That(BotBuffRules.IsPureCaster(new ClassArmsman()), Is.False);
            Assert.That(BotBuffRules.IsPureCaster((ICharacterClass)null), Is.False);
            Assert.That(BotBuffRules.IsWastedOn(null, gust), Is.False, "no target, no class: not judged");
        }
    }
}
