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
    }
}
