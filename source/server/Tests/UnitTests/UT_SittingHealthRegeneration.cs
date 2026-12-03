using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-03: resting/sitting out of combat uses one fixed
    /// amount for every resource: 7.5% of the maximum. The first three ticks are
    /// 3 seconds apart, then the rest are 1 second apart; native regeneration adds
    /// nothing.</summary>
    [TestFixture]
    public class UT_SittingHealthRegeneration
    {
        [Test]
        public void FirstThreeRestTicksAreThreeSecondsThenOneSecond()
        {
            Assert.Multiple(() =>
            {
                Assert.That(ClassicRestRegeneration.RestTickInterval(0), Is.EqualTo(3000));
                Assert.That(ClassicRestRegeneration.RestTickInterval(1), Is.EqualTo(3000));
                Assert.That(ClassicRestRegeneration.RestTickInterval(2), Is.EqualTo(3000));
                Assert.That(ClassicRestRegeneration.RestTickInterval(3), Is.EqualTo(1000));
                Assert.That(ClassicRestRegeneration.RestTickInterval(4), Is.EqualTo(1000));
            });
        }

        [Test]
        public void RestTickIsSevenPointFivePercentOfMaximum()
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
