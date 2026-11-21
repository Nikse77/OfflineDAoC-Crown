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
}
