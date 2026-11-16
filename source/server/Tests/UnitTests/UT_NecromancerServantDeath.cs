using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-16: in RvR a bot necromancer dies with its servant; elsewhere it is left with 1 health.</summary>
    [TestFixture]
    public class UT_NecromancerServantDeath
    {
        [TestCase(1, 11, true, TestName = "Albion's frontier zone")]
        [TestCase(100, 111, true, TestName = "Midgard's frontier zone")]
        [TestCase(200, 214, true, TestName = "Hibernia's frontier zone")]
        [TestCase(250, 0, true, TestName = "a battleground")]
        [TestCase(253, 0, true, TestName = "the last battleground")]
        [TestCase(1, 1, false, TestName = "Cotswold, the homeland in the same region as the frontier")]
        [TestCase(100, 100, false, TestName = "a homeland zone of Midgard")]
        [TestCase(51, 51, false, TestName = "a Shrouded Isles region")]
        [TestCase(10, 0, false, TestName = "a city")]
        public void OnlyTheFrontierAndTheBattlegroundsAreRvR(int region, int zone, bool expected) =>
            Assert.That(GameBot.NecromancerDiesWithItsServant((ushort)region, (ushort)zone), Is.EqualTo(expected));
    }
}
