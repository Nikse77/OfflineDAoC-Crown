using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-02: seated health recovery out of combat refills at
    /// most in 30 seconds, ten 3-second ticks of 10% maximum health.</summary>
    [TestFixture]
    public class UT_SittingHealthRegeneration
    {
        [Test]
        public void SittingWindowIsThirtySeconds()
        {
            int tick = ClassicRestRegeneration.HealthAndPowerInterval(sitting: true, inCombat: false);

            Assert.That(ClassicRestRegeneration.SittingHealthRecoveryTicks * tick,
                Is.EqualTo(ClassicRestRegeneration.SittingHealthRecoverySeconds * 1000));
        }

        [TestCase(0, 1800, 180)]
        [TestCase(15, 1800, 180)]
        [TestCase(500, 1800, 500)]
        [TestCase(0, 1, 1)]
        public void SittingHealthTickKeepsStrongerNativeRegen(int native, int maximum, int expected)
        {
            Assert.That(ClassicRestRegeneration.SittingHealthPerTick(native, maximum),
                Is.EqualTo(expected));
        }

        [TestCase(1)]
        [TestCase(100)]
        [TestCase(1800)]
        [TestCase(2500)]
        public void TenSittingTicksRestoreFullHealth(int maximum)
        {
            int perTick = ClassicRestRegeneration.SittingHealthPerTick(0, maximum);

            Assert.That(perTick * ClassicRestRegeneration.SittingHealthRecoveryTicks,
                Is.GreaterThanOrEqualTo(maximum));
        }
    }
}
