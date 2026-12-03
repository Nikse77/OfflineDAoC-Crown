using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-03: resting/sitting out of combat uses one fixed
    /// tick for every resource: 7.5% of the maximum every 3 seconds, with the
    /// first tick after 3 seconds and no bonus from native regeneration.</summary>
    [TestFixture]
    public class UT_SittingHealthRegeneration
    {
        [Test]
        public void RestTickIsSevenPointFivePercentEveryThreeSeconds()
        {
            Assert.Multiple(() =>
            {
                Assert.That(ClassicRestRegeneration.RestTickIntervalMilliseconds, Is.EqualTo(3000));
                Assert.That(ClassicRestRegeneration.RestTickAmount(1000), Is.EqualTo(75));
                Assert.That(ClassicRestRegeneration.RestTickAmount(100), Is.EqualTo(8));
                Assert.That(ClassicRestRegeneration.RestTickAmount(1), Is.EqualTo(1));
            });
        }

        [TestCase(1)]
        [TestCase(100)]
        [TestCase(1800)]
        [TestCase(2500)]
        public void FourteenRestTicksRestoreFullHealth(int maximum)
        {
            int perTick = ClassicRestRegeneration.RestTickAmount(maximum);

            Assert.That(perTick * 14, Is.GreaterThanOrEqualTo(maximum));
        }

        [Test]
        public void RestingUsesThePlayerThreeSecondInterval()
        {
            Assert.That(ClassicRestRegeneration.HealthAndPowerInterval(sitting: true, inCombat: false),
                Is.EqualTo(ClassicRestRegeneration.RestTickIntervalMilliseconds));
        }
    }
}
