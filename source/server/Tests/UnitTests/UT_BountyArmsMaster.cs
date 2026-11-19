using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_BountyArmsMaster
    {
        // The tool that writes the lists (add_bounty_arms.py) names them the same way: a change here must go there too.
        [TestCase(1, "bounty_arms_1")]
        [TestCase(32, "bounty_arms_32")]
        [TestCase(56, "bounty_arms_56")]
        public void EachClassHasItsOwnList(int classId, string expected) =>
            Assert.That(BountyArmsMaster.ListIdFor(classId), Is.EqualTo(expected));

        // The tool writes the ids as bp_<class>_<kind>; the master takes back those and nothing else.
        [TestCase("bp_paladin_slash", true)]
        [TestCase("bp_infiltrator_slash_left", true)]
        [TestCase("Arcanium_Sword_of_the_Scaled", false)]
        [TestCase("", false)]
        [TestCase(null, false)]
        public void TheMasterTakesBackItsOwnArmsOnly(string itemId, bool expected) =>
            Assert.That(BountyArmsMaster.IsOneOfMyArms(itemId), Is.EqualTo(expected));
    }
}
