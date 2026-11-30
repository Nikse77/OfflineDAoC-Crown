using DOL.GS.PropertyCalc;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: the stealth movement rule is shared by players and gamebots.</summary>
    [TestFixture]
    public class UT_StealthSpeed
    {
        [TestCase(50, 39d, 10d, false, 0.5995)]
        [TestCase(50, 35d, 0d, false, 0.525)]
        [TestCase(50, 50d, 15d, false, 0.69)]
        [TestCase(50, 20d, 0d, false, 0.45)]
        [TestCase(20, 20d, 0d, false, 0.6)]
        [TestCase(50, 51d, 0d, false, 0.6)]
        [TestCase(50, 50d, 0d, true, 1.2)]
        [TestCase(50, 50d, 10d, true, 1.32)]
        public void TheOldStealthPenaltyIsPinned(int level, double stealthSpec, double mosPercent, bool shadowRun, double expected) =>
            Assert.That(MaxSpeedCalculator.StealthSpeedMultiplier(level, stealthSpec, mosPercent, shadowRun),
                Is.EqualTo(expected).Within(0.0001));
    }
}
