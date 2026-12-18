using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-18: a bot does not abandon a dying enemy (BotDyingTarget).</summary>
    [TestFixture]
    public class UT_BotDyingTarget
    {
        [Test]
        public void ADyingEnemyInReachIsKept()
        {
            Assert.Multiple(() =>
            {
                Assert.That(BotDyingTarget.Keeps(true, 24, true, true), Is.True, "below 25%");
                Assert.That(BotDyingTarget.Keeps(true, 25, true, true), Is.False, "at 25%");
                Assert.That(BotDyingTarget.Keeps(false, 10, true, true), Is.False, "dead or gone");
                Assert.That(BotDyingTarget.Keeps(true, 10, false, true), Is.False, "out of reach");
                Assert.That(BotDyingTarget.Keeps(true, 10, true, false), Is.False, "no longer fightable (mezzed, a pet, not attackable)");
            });
        }

        [Test]
        public void RangedBotsReachFartherThanMelee()
        {
            Assert.That(BotDyingTarget.Reach(true, 200), Is.EqualTo(BotDyingTarget.RangedReach));
            Assert.That(BotDyingTarget.Reach(false, 200), Is.EqualTo(200 + BotDyingTarget.MeleeChaseMargin));
        }
    }
}
