using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-11-16: in a PvP stalemate the bot goes for the healer of its target's group.</summary>
    [TestFixture]
    public class UT_StalemateHealer
    {
        [TestCase(false, true, true, true, false, 800, true, TestName = "a living healer of the target's realm in reach is the one to go for")]
        [TestCase(true, true, true, true, false, 800, false, TestName = "never the target itself")]
        [TestCase(false, false, true, true, false, 800, false, TestName = "not a dead one")]
        [TestCase(false, true, false, true, false, 800, false, TestName = "not one of another realm")]
        [TestCase(false, true, true, false, false, 800, false, TestName = "not a member that does not heal")]
        [TestCase(false, true, true, true, true, 800, false, TestName = "not one the bot already let go of")]
        [TestCase(false, true, true, true, false, 2001, false, TestName = "not one beyond the search radius")]
        [TestCase(false, true, true, true, false, 2000, true, TestName = "the radius itself is in reach")]
        public void OnlyALivingHealerInReachIsGoneFor(bool isTarget, bool alive, bool sameRealm, bool healerClass, bool ignored, int distance, bool expected) =>
            Assert.That(AutonomousWorldBotController.IsHealerToGoFor(isTarget, alive, sameRealm, healerClass, ignored, distance), Is.EqualTo(expected));

        [TestCase(9_999L, false, true, false, false, false, TestName = "before 10 seconds the bot stays on its target")]
        [TestCase(10_000L, false, true, false, false, true, TestName = "at 10 seconds it goes for the healer")]
        [TestCase(89_999L, false, true, false, false, true, TestName = "up to the 90 seconds of the stalemate it may go for the healer")]
        [TestCase(90_000L, false, true, false, false, false, TestName = "from 90 seconds the stalemate rule takes over")]
        [TestCase(40_000L, true, true, false, false, false, TestName = "a bot already on a healer does not hop to another")]
        [TestCase(40_000L, false, false, false, false, false, TestName = "a bot that only holds a target and does not fight stays")]
        [TestCase(40_000L, false, true, true, false, false, TestName = "one switch for a target in 90 seconds, not one at every tick")]
        [TestCase(40_000L, false, true, false, true, false, TestName = "a class with heal lines, which heals instead of damaging, stays")]
        public void TheBotGoesForTheHealerAfterTenSeconds(long stalledMilliseconds, bool targetIsHealer, bool engaged, bool switchedRecently, bool botIsSupport, bool expected) =>
            Assert.That(AutonomousWorldBotController.SwitchesToHealer(stalledMilliseconds, targetIsHealer, engaged, switchedRecently, botIsSupport), Is.EqualTo(expected));
    }
}
