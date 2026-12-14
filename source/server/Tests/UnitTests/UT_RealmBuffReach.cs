using DOL.Database;
using DOL.GS;
using DOL.GS.Spells;
using NUnit.Framework;

namespace DOL.UnitTests;

[TestFixture]
public class UT_RealmBuffReach
{
    [TestCase(true, false, false, true)]   // on the caster
    [TestCase(false, true, false, true)]   // a necromancer pet's owner
    [TestCase(false, false, true, true)]   // a member of the caster's group (owner 2026-11-21)
    [TestCase(false, false, false, false)] // somebody outside the group: only that one
    public void ARealmBuffOnTheCasterOrAGroupMemberReachesTheGroup(bool self, bool petOwner, bool inGroup, bool expected) =>
        Assert.That(SpellHandler.RealmBuffReachesTheGroup(self, petOwner, inGroup), Is.EqualTo(expected));

    [TestCase("StrengthBuff", "Realm", 0, 600, true)]
    [TestCase("CombatSpeedBuff", "Realm", 0, 1200, true)]
    [TestCase("StrengthBuff", "Realm", 1, 600, false)]     // concentration keeps its target rule
    [TestCase("HealthRegenBuff", "Realm", 0, 600, false)]  // healing spell, not a group realm buff
    [TestCase("StrengthBuff", "Group", 0, 600, false)]
    [TestCase("Bomber", "Realm", 0, 600, false)]
    public void OnlyTimedGroupRealmBuffsDefaultToTheCasterAndReachTheGroup(string type, string target, int concentration, int duration, bool expected)
    {
        var spell = new Spell(new DbSpell
        {
            SpellID = 99991, Type = type, Target = target, Concentration = concentration, Duration = duration, Value = 10
        }, 1);
        Assert.That(SpellHandler.IsGroupRealmBuff(spell), Is.EqualTo(expected));
    }
}
