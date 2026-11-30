using DOL.GS.PropertyCalc;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-30: stealth speed is 50% at Stealth 0 and 82% at full Stealth; MoS adds 6/12/18 points.</summary>
    [TestFixture]
    public class UT_StealthSpeed
    {
        [TestCase(50, 0d, 0d, false, 0.50)]
        [TestCase(50, 35d, 0d, false, 0.724)]
        [TestCase(50, 39d, 0d, false, 0.7496)]
        [TestCase(50, 50d, 0d, false, 0.82)]
        [TestCase(50, 51d, 0d, false, 0.82)]
        [TestCase(20, 10d, 0d, false, 0.66)]
        [TestCase(20, 20d, 0d, false, 0.82)]
        [TestCase(50, 50d, 6d, false, 0.88)]
        [TestCase(50, 50d, 12d, false, 0.94)]
        [TestCase(50, 50d, 18d, false, 1.00)]
        [TestCase(50, 35d, 18d, false, 0.904)]
        [TestCase(50, 39d, 18d, false, 0.9296)]
        [TestCase(50, 50d, 0d, true, 1.64)]
        [TestCase(50, 50d, 18d, true, 2.00)]
        public void TheNewStealthPenaltyIsPinned(int level, double stealthSpec, double mosPoints, bool shadowRun, double expected) =>
            Assert.That(MaxSpeedCalculator.StealthSpeedMultiplier(level, stealthSpec, mosPoints, shadowRun),
                Is.EqualTo(expected).Within(0.0001));
    }
}
