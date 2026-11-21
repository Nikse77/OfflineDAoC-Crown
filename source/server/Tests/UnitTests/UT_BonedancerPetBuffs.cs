using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

/// <summary>Owner 2026-11-21: only the owner buffs the Animist's turrets, the Bonedancer's pets and the Theurgist's elementals.</summary>
[TestFixture]
public class UT_BonedancerPetBuffs
{
    [TestCase(typeof(TurretPet), false, true, TestName = "nobody but the Animist buffs its turret")]
    [TestCase(typeof(TurretFnfPet), false, true, TestName = "nobody but the Animist buffs its shroom")]
    [TestCase(typeof(TurretMainPetCaster), false, true, TestName = "nobody but the Animist buffs its caster turret")]
    [TestCase(typeof(CommanderPet), false, true, TestName = "nobody but the Bonedancer buffs its commander")]
    [TestCase(typeof(BdSubPet), false, true, TestName = "nobody but the Bonedancer buffs a sub-pet")]
    [TestCase(typeof(BdPet), false, true, TestName = "nobody but the Bonedancer buffs a pet")]
    [TestCase(typeof(TheurgistAirPet), false, true, TestName = "nobody but the Theurgist buffs its air elemental")]
    [TestCase(typeof(TheurgistPet), false, true, TestName = "nobody but the Theurgist buffs its elemental")]
    [TestCase(typeof(TurretFnfPet), true, false, TestName = "the Animist buffs its own shroom")]
    [TestCase(typeof(BdSubPet), true, false, TestName = "the Bonedancer buffs its own sub-pet")]
    [TestCase(typeof(TheurgistIcePet), true, false, TestName = "the Theurgist buffs its own elemental")]
    [TestCase(typeof(GameSummonedPet), false, false, TestName = "another summoned pet is buffed as before")]
    [TestCase(typeof(NecromancerPet), false, false, TestName = "a Necromancer's pet is buffed as before")]
    [TestCase(typeof(GameNPC), false, false, TestName = "an NPC is buffed as before")]
    public void OnlyTheOwnerBuffsTheseThreePets(System.Type petType, bool ownerIsCaster, bool excluded) =>
        Assert.That(BotGroupPetBuffTargets.IsExcludedPet(petType, ownerIsCaster), Is.EqualTo(excluded));
}
