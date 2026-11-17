using DOL.GS;
using DOL.GS.PlayerClass;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-11-17: the order of a bot's buffs: first, speed, own dexterity, Dex/Qui, Str/Con, acuity, the rest.</summary>
[TestFixture]
public class UT_BuffCastingStep
{
    private static Spell NewSpell(eSpellType type, eSpellTarget target = eSpellTarget.REALM) =>
        new(new DOL.Database.DbSpell { Type = type.ToString(), Target = target.ToString() }, 1);

    [Test]
    public void TheOrderIsOwnDexteritySpeedTheShamansEnduranceThenTheDoubleBuffsAndAcuityThenTheRest()
    {
        Assert.That(new[] { BotBuffRules.StepOwnDexterity, BotBuffRules.StepSpeed, BotBuffRules.StepFirst, BotBuffRules.StepDexterityQuickness,
            BotBuffRules.StepStrengthConstitution, BotBuffRules.StepAcuity, BotBuffRules.StepConstitution, BotBuffRules.StepDexterity,
            BotBuffRules.StepStrength, BotBuffRules.StepRest, BotBuffRules.StepArmorFactor }, Is.Ordered);
        var shaman = new ClassShaman();
        var cleric = new ClassCleric();
        Assert.That(BotBuffRules.CastingStep(shaman, NewSpell(eSpellType.EnduranceRegenBuff), false, false), Is.EqualTo(BotBuffRules.StepFirst));
        Assert.That(BotBuffRules.CastingStep(cleric, NewSpell(eSpellType.SpeedEnhancement), true, false), Is.EqualTo(BotBuffRules.StepSpeed));
        Assert.That(BotBuffRules.CastingStep(cleric, NewSpell(eSpellType.SpeedEnhancement), false, false), Is.EqualTo(BotBuffRules.StepRest));
        Assert.That(BotBuffRules.CastingStep(cleric, NewSpell(eSpellType.DexterityQuicknessBuff), false, false), Is.EqualTo(BotBuffRules.StepOwnDexterity));
        Assert.That(BotBuffRules.CastingStep(cleric, NewSpell(eSpellType.DexterityBuff), false, false), Is.EqualTo(BotBuffRules.StepOwnDexterity));
        Assert.That(BotBuffRules.CastingStep(cleric, NewSpell(eSpellType.DexterityQuicknessBuff), false, true), Is.EqualTo(BotBuffRules.StepDexterityQuickness));
        Assert.That(BotBuffRules.CastingStep(cleric, NewSpell(eSpellType.StrengthConstitutionBuff), false, false), Is.EqualTo(BotBuffRules.StepStrengthConstitution));
        Assert.That(BotBuffRules.CastingStep(cleric, NewSpell(eSpellType.AcuityBuff), false, false), Is.EqualTo(BotBuffRules.StepAcuity));
        Assert.That(BotBuffRules.CastingStep(cleric, NewSpell(eSpellType.ArmorAbsorptionBuff), false, false), Is.EqualTo(BotBuffRules.StepRest));
    }

    [Test]
    public void TheSingleStatBuffsGoConstitutionDexterityStrengthAndArmorFactorIsLast()
    {
        var cleric = new ClassCleric();
        Assert.That(BotBuffRules.CastingStep(cleric, NewSpell(eSpellType.ConstitutionBuff), false, false), Is.EqualTo(BotBuffRules.StepConstitution));
        Assert.That(BotBuffRules.CastingStep(cleric, NewSpell(eSpellType.DexterityBuff), false, true), Is.EqualTo(BotBuffRules.StepDexterity));
        Assert.That(BotBuffRules.CastingStep(cleric, NewSpell(eSpellType.StrengthBuff), false, false), Is.EqualTo(BotBuffRules.StepStrength));
        foreach (eSpellType armor in new[] { eSpellType.BaseArmorFactorBuff, eSpellType.SpecArmorFactorBuff, eSpellType.PaladinArmorFactorBuff })
            Assert.That(BotBuffRules.CastingStep(cleric, NewSpell(armor), false, false), Is.EqualTo(BotBuffRules.StepArmorFactor));
        Assert.That(BotBuffRules.StepArmorFactor, Is.GreaterThan(BotBuffRules.StepRest));
    }

    [Test]
    public void ASelfGroupOrRealmStatBuffCountsButAPetsDoesNot()
    {
        var cleric = new ClassCleric();
        Assert.That(BotBuffRules.CastingStep(cleric, NewSpell(eSpellType.StrengthConstitutionBuff, eSpellTarget.SELF), false, false), Is.EqualTo(BotBuffRules.StepStrengthConstitution));
        Assert.That(BotBuffRules.CastingStep(cleric, NewSpell(eSpellType.StrengthConstitutionBuff, eSpellTarget.GROUP), false, false), Is.EqualTo(BotBuffRules.StepStrengthConstitution));
        Assert.That(BotBuffRules.CastingStep(cleric, NewSpell(eSpellType.StrengthConstitutionBuff, eSpellTarget.PET), false, false), Is.EqualTo(BotBuffRules.StepRest));
        Assert.That(BotBuffRules.CastingStep(cleric, NewSpell(eSpellType.DexterityQuicknessBuff, eSpellTarget.PET), false, true), Is.EqualTo(BotBuffRules.StepRest));
    }
}
