using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

[TestFixture]
public class UT_BonedancerPetBuffs
{
    // ownerIsBonedancer, ownerIsCaster
    [TestCase(true, false, true, TestName = "a healer does not buff a Bonedancer's pets")]
    [TestCase(true, true, false, TestName = "the Bonedancer buffs its own pets")]
    [TestCase(false, false, false, TestName = "another class's pets are buffed as before")]
    [TestCase(false, true, false, TestName = "a caster buffs its own pets as before")]
    public void OnlyTheBonedancerBuffsItsPets(bool ownerIsBonedancer, bool ownerIsCaster, bool excluded) =>
        Assert.That(BotGroupPetBuffTargets.IsExcluded(ownerIsBonedancer, ownerIsCaster), Is.EqualTo(excluded));
}
