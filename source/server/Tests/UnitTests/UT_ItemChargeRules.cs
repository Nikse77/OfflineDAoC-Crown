using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-30: the two-minute wait between different charged items is gone. Each charged item keeps its
    /// own reuse timestamp, so another item never delays it, and the same item still waits its CanUseEvery.
    /// </summary>
    [TestFixture]
    public class UT_ItemChargeRules
    {
        [Test]
        public void DifferentChargedItemsHaveDifferentReuseKeys()
        {
            Assert.That(GamePlayer.ChargedItemReuseKey("charge-a"),
                Is.Not.EqualTo(GamePlayer.ChargedItemReuseKey("charge-b")));
        }

        [Test]
        public void TheSameChargeStillWaitsForItsOwnReuse()
        {
            const long used = 1_000_000;

            Assert.Multiple(() =>
            {
                Assert.That(GamePlayer.CanUseChargedItem(used, used, 60), Is.False, "immediately after use");
                Assert.That(GamePlayer.CanUseChargedItem(used + 59_999, used, 60), Is.False, "one millisecond early");
                Assert.That(GamePlayer.CanUseChargedItem(used + 60_000, used, 60), Is.True, "exactly at the reuse");
                Assert.That(GamePlayer.CanUseChargedItem(used, 0, 60), Is.True, "never used before");
            });
        }

        [Test]
        public void AChargeWithNoReuseWaitsAtLeastFiveSeconds()
        {
            const long used = 1_000_000;

            Assert.Multiple(() =>
            {
                Assert.That(GamePlayer.ChargedItemReuseSeconds(0), Is.EqualTo(5));
                Assert.That(GamePlayer.ChargedItemReuseSeconds(3), Is.EqualTo(5));
                Assert.That(GamePlayer.ChargedItemReuseSeconds(5), Is.EqualTo(5));
                Assert.That(GamePlayer.ChargedItemReuseSeconds(60), Is.EqualTo(60));
                Assert.That(GamePlayer.CanUseChargedItem(used, used, 0), Is.False, "immediately after use");
                Assert.That(GamePlayer.CanUseChargedItem(used + 4_999, used, 0), Is.False, "one millisecond early");
                Assert.That(GamePlayer.CanUseChargedItem(used + 5_000, used, 0), Is.True, "at five seconds");
            });
        }
    }
}
