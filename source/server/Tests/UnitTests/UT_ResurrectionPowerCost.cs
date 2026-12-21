using DOL.GS.Spells;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-21: a resurrection costs 20% of maximum power at equal level, scaled by target level, at least 5%.</summary>
    [TestFixture]
    public class UT_ResurrectionPowerCost
    {
        [TestCase(663, 50, 50, 132)]
        [TestCase(663, 40, 50, 106)]
        [TestCase(663, 25, 50, 66)]
        [TestCase(663, 10, 50, 33)]
        [TestCase(663, 1, 50, 33)]
        [TestCase(500, 50, 40, 125)]
        public void TheCostScalesWithTheTargetsLevel(int maxMana, int targetLevel, int casterLevel, int expected) =>
            Assert.That(ResurrectSpellHandler.ResurrectionPowerCost(maxMana, targetLevel, casterLevel), Is.EqualTo(expected));
    }
}
