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
    }
}
